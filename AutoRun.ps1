# ===== SETTINGS (edit these two lines) =====
$StartKey = 'F10'   # key that starts/resumes the hold. Examples: F9, F10, F11, Home, Insert, Q, X, NumPad0
$Sound    = $false   # $true = beep on play/pause, $false = silent
# ===========================================
$m = New-Object System.Threading.Mutex($false, 'Local\AutoRunW')
if (-not $m.WaitOne(0)) { exit }
Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
public static class AutoW {
    delegate IntPtr HookProc(int n, IntPtr w, IntPtr l);
    static HookProc proc = Callback;
    static IntPtr hook;
    static bool holding;
    public static int StartVk = 0x79;
    public static bool Sound = true;
    [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint tid);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessage(out IntPtr msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    static void Beep(int hz) { if (!Sound) return; ThreadPool.QueueUserWorkItem(_ => Console.Beep(hz, 100)); }
    static void Press() { keybd_event(0x57, 0x11, 8, UIntPtr.Zero); }
    static void Release() { keybd_event(0x57, 0x11, 10, UIntPtr.Zero); }
    static IntPtr Callback(int n, IntPtr w, IntPtr l) {
        if (n >= 0 && (Marshal.ReadInt32(l, 8) & 0x10) == 0) {
            int msg = (int)w, vk = Marshal.ReadInt32(l);
            bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
            if (vk == 0x23 && down) PostQuitMessage(0);
            else if (vk == StartVk) {
                if (down && !holding) {
                    holding = true;
                    Beep(800);
                    ThreadPool.QueueUserWorkItem(_ => Press());
                }
                if (down || up) return (IntPtr)1;
            }
            else if (vk == 0x57 && down && holding) { holding = false; Beep(500); }
        }
        return CallNextHookEx(hook, n, w, l);
    }
    public static void Run() {
        hook = SetWindowsHookEx(13, proc, GetModuleHandle(Process.GetCurrentProcess().MainModule.ModuleName), 0);
        IntPtr msg;
        while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWindowsHookEx(hook);
        if (holding) Release();
    }
}
'@
Add-Type -AssemblyName System.Windows.Forms

function Save-Setting([string]$pattern, [string]$value) {
    $text = [IO.File]::ReadAllText($PSCommandPath)
    $text = [regex]::Replace($text, $pattern, $value, 'Multiline')
    [IO.File]::WriteAllText($PSCommandPath, $text)
}

function Show-Screen {
    $sd = if ($Sound) { 'ON  (high beep = play, low beep = pause)' } else { 'OFF (silent)' }
    Clear-Host
    Write-Host ''
    Write-Host '  AUTORUN W' -ForegroundColor Cyan
    Write-Host '  ---------' -ForegroundColor Cyan
    Write-Host '  HOW IT WORKS' -ForegroundColor Yellow
    Write-Host '   - Press Enter to get ready. Nothing happens yet.'
    Write-Host "   - Press $StartKey and the script holds the W key down for you."
    Write-Host '   - Press W yourself to pause (you take control).'
    Write-Host "   - Press $StartKey to play again."
    Write-Host '   - Press End to quit and release W.'
    Write-Host ''
    Write-Host '  SETTINGS' -ForegroundColor Yellow
    Write-Host "   - Play key: $StartKey"
    Write-Host "   - Sound:    $sd"
    Write-Host "   - Saved in: $PSCommandPath"
    Write-Host ''
    Write-Host '  Press ENTER when ready.  K = change play key.  S = sound on/off.' -ForegroundColor Green
    Write-Host ''
}

try { $k = [Enum]::Parse([System.Windows.Forms.Keys], $StartKey, $true) } catch { Write-Host "Unknown StartKey '$StartKey'. Use a key name like F9, Home, Q." -ForegroundColor Red; Start-Sleep 8; exit }
if ($k -in 'W','End') { Write-Host "StartKey cannot be $k." -ForegroundColor Red; Start-Sleep 8; exit }

Show-Screen
while ($true) {
    $c = [Console]::ReadKey($true).Key
    if ($c -eq 'Enter') { break }
    if ($c -eq 'K') {
        Write-Host ''
        Write-Host ''
        Write-Host '  Press the new play key now (Esc to cancel)...' -ForegroundColor Green
        while ($true) {
            $n = [Console]::ReadKey($true).Key
            if ($n -eq 'Escape') { break }
            if ([int]$n -eq 0) { continue }
            $nk = [System.Windows.Forms.Keys][int]$n
            if ($nk -in 'W','End') { Write-Host "  $nk cannot be the play key. Try another (Esc to cancel)." -ForegroundColor Red; continue }
            $k = $nk
            $StartKey = "$nk"
            Save-Setting "^\`$StartKey\s*=\s*'[^']*'" "`$StartKey = '$StartKey'"
            break
        }
    }
    elseif ($c -eq 'S') {
        $Sound = -not $Sound
        Save-Setting '^\$Sound(\s*)=\s*\$(true|false)' ('$Sound$1= $' + "$Sound".ToLower())
    }
    else { continue }
    Show-Screen
}
Write-Host "  Ready. Press $StartKey in your game to start running. Press End to quit." -ForegroundColor Cyan

[AutoW]::StartVk = [int]$k
[AutoW]::Sound = [bool]$Sound
[AutoW]::Run()

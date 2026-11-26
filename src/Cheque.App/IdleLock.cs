using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Cheque.Data;

namespace Cheque.App;

// Locks the screen after a quiet time. Any mouse or keyboard use in any window of the program counts as use.
public static class IdleLock
{
    private static DispatcherTimer? _timer;
    private static long _lastInput;
    private static int _minutes;
    private static bool _locked;
    private static Window? _main;
    private static Action? _signOut;

    public static bool IsLocked => _locked;

    public static void Start(Window main, Action signOut)
    {
        Stop();
        _main = main;
        _signOut = signOut;
        _lastInput = Environment.TickCount64;
        Reload();

        InputManager.Current.PreProcessInput += OnInput;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    public static void Stop()
    {
        InputManager.Current.PreProcessInput -= OnInput;
        _timer?.Stop();
        _timer = null;
        _main = null;
        _signOut = null;
    }

    // Reads the minutes again (the Admin may have changed them)
    public static void Reload()
    {
        try { _minutes = new SettingsService(AppDb.Open, Session.UserName).AutoLockMinutes(); }
        catch { _minutes = SettingsService.DefaultAutoLockMinutes; }
    }

    private static void OnInput(object sender, PreProcessInputEventArgs e)
    {
        if (_locked) return;
        if (e.StagingItem.Input is MouseEventArgs or KeyboardEventArgs)
            _lastInput = Environment.TickCount64;
    }

    private static void Check()
    {
        if (_locked || _minutes <= 0 || _main == null) return;
        if (Environment.TickCount64 - _lastInput < _minutes * 60_000L) return;
        Lock();
    }

    private static void Lock()
    {
        if (_main == null) return;
        _locked = true;
        try
        {
            try { DatabaseSetup.Audit(AppPaths.DbFile, Session.KeyHex, Session.UserName, "SCREEN_LOCKED", $"after {_minutes} minutes without use"); }
            catch { /* locking must always work */ }

            Notifier.CloseAll();             // no payment details left on the screen while it is locked
            var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible) ?? _main;
            var lockWindow = new LockWindow();
            if (owner.IsVisible) lockWindow.Owner = owner;

            var unlocked = lockWindow.ShowDialog() == true;
            _lastInput = Environment.TickCount64;
            if (!unlocked) _signOut?.Invoke();
        }
        finally { _locked = false; }
    }
}

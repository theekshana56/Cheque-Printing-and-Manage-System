using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Cheque.Core;
using Cheque.Data;

namespace Cheque.App;

// The Find window's list, kept in memory for speed. Loaded in the background after sign-in and refreshed
// each time Find opens, so it always reflects the latest cheques without making anyone wait.
public static class FindIndex
{
    private static List<FindEntry> _entries = new();
    private static Task? _loading;

    public static IReadOnlyList<FindEntry> Entries => _entries;
    public static bool Ready { get; private set; }

    public static Task RefreshAsync()
    {
        if (_loading is { IsCompleted: false }) return _loading;

        var user = Session.UserName;
        _loading = Task.Run(() =>
        {
            try
            {
                var list = new FindService(AppDb.Open, user).LoadAll();
                if (Session.UserName == user)       // still the same person signed in
                {
                    _entries = list;
                    Ready = true;
                }
            }
            catch { /* Find keeps the last list it had */ }
        });
        return _loading;
    }

    public static void Clear()
    {
        _entries = new();
        Ready = false;
    }
}

using System;
using System.Windows.Input;

namespace Cafe.Launcher.Testing;

internal sealed class RecorderCommand : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecuteResult { get; set; } = true;

    public int ExecuteCount { get; private set; }

    public bool CanExecute(object? parameter) => CanExecuteResult;

    public void Execute(object? parameter) => ExecuteCount++;
}

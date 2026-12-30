using Cafe.Launcher.Core.Models;
using Cafe.Launcher.Testing;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.Tests;

public sealed class CloseBehaviorPromptViewModelTests
{
    [Theory]
    [InlineData(CloseBehaviors.Minimize, CloseBehaviors.Minimize)]
    [InlineData(CloseBehaviors.Exit, CloseBehaviors.Exit)]
    [InlineData("unknown", CloseBehaviors.Minimize)]
    public void Show_InitializesSelectedBehaviorAndDefaultsRememberChoiceToTrue(
        string initialBehavior,
        string expectedSelection)
    {
        var vm = new CloseBehaviorPromptViewModel(new RecordingDiagnostics());
        vm.RememberChoice = false;

        vm.Show(initialBehavior);

        Assert.True(vm.IsVisible);
        Assert.Equal(expectedSelection, vm.SelectedBehavior);
        Assert.True(vm.RememberChoice);
    }

    [Fact]
    public async Task ConfirmCommand_HidesDialogAndInvokesSubscribersWithSelection()
    {
        var vm = new CloseBehaviorPromptViewModel(new RecordingDiagnostics());
        string? receivedBehavior = null;
        bool? receivedRemember = null;
        vm.Confirmed += (behavior, remember) =>
        {
            Assert.False(vm.IsVisible);
            receivedBehavior = behavior;
            receivedRemember = remember;
            return Task.CompletedTask;
        };

        vm.Show(CloseBehaviors.Minimize);
        vm.SelectedBehavior = CloseBehaviors.Exit;
        vm.RememberChoice = false;

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(vm.IsVisible);
        Assert.Equal(CloseBehaviors.Exit, receivedBehavior);
        Assert.False(receivedRemember);
    }

    [Fact]
    public void CancelCommand_HidesDialogWithoutRaisingConfirmed()
    {
        var vm = new CloseBehaviorPromptViewModel(new RecordingDiagnostics());
        var confirmed = false;
        vm.Confirmed += (_, _) =>
        {
            confirmed = true;
            return Task.CompletedTask;
        };

        vm.Show(CloseBehaviors.Minimize);
        vm.CancelCommand.Execute(null);

        Assert.False(vm.IsVisible);
        Assert.False(confirmed);
    }

    [Fact]
    public async Task ConfirmCommand_WhenHandlerThrows_LogsErrorWithoutPropagating()
    {
        var diagnostics = new RecordingDiagnostics();
        var vm = new CloseBehaviorPromptViewModel(diagnostics);
        vm.Confirmed += (_, _) => throw new InvalidOperationException("boom");

        vm.Show(CloseBehaviors.Minimize);

        await vm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(vm.IsVisible);
        Assert.Contains(diagnostics.Errors, entry => entry.Title == "CloseBehaviorPrompt");
    }
}

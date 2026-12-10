using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Input;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// One modal surface's registration: the kind, where its visibility flag lives,
/// what the stack shows for it, and which command Escape dispatches to. One
/// record replaces the watcher method, escape-switch arm, and mapping arm a
/// modal used to need across <c>ShellLifecycle</c>.
/// </summary>
internal sealed record ModalRegistration(
    ModalKind Kind,
    INotifyPropertyChanged Source,
    string VisibilityPropertyName,
    Func<bool> IsVisible,
    IModalContentViewModel Content,
    ICommand EscapeCommand);

/// <summary>
/// Drives the modal host stack from the registrations: a visibility property
/// flipping opens or closes its kind, and Escape dispatches to the top entry's
/// registered command. Only the registered visibility property itself triggers
/// a sync — unrelated property changes on the same source must never re-open a
/// lower entry and yank it above a modal stacked on top of it.
/// </summary>
internal sealed class ModalRegistrar : IDisposable
{
    private readonly ModalHostViewModel modalHost;
    private readonly List<ModalRegistration> registrations = [];
    private readonly Dictionary<object, List<ModalRegistration>> registrationsBySource =
        new(ReferenceEqualityComparer.Instance);

    public ModalRegistrar(ModalHostViewModel modalHost)
    {
        this.modalHost = modalHost;
    }

    public void Register(ModalRegistration registration)
    {
        registrations.Add(registration);
        if (!registrationsBySource.TryGetValue(registration.Source, out var sourceRegistrations))
        {
            sourceRegistrations = [];
            registrationsBySource.Add(registration.Source, sourceRegistrations);
            registration.Source.PropertyChanged += OnSourcePropertyChanged;
        }

        sourceRegistrations.Add(registration);
    }

    /// <summary>Executes the escape command registered for <paramref name="kind"/>; false when unregistered.</summary>
    public bool TryDispatchEscape(ModalKind kind)
    {
        var registration = registrations.Find(item => item.Kind == kind);
        if (registration is null)
        {
            return false;
        }

        registration.EscapeCommand.Execute(null);
        return true;
    }

    private void OnSourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is null || !registrationsBySource.TryGetValue(sender, out var sourceRegistrations))
        {
            return;
        }

        // 同一来源（如 DialogsViewModel）可承载多个模态的可见性旗标，
        // 仅遍历该来源下已注册的项并匹配对应的可见性属性名。
        foreach (var registration in sourceRegistrations)
        {
            if (e.PropertyName == registration.VisibilityPropertyName)
            {
                Sync(registration);
            }
        }
    }

    private void Sync(ModalRegistration registration)
    {
        if (registration.IsVisible())
        {
            modalHost.Open(registration.Kind, registration.Content);
        }
        else
        {
            modalHost.Close(registration.Kind);
        }
    }

    public void Dispose()
    {
        foreach (var source in registrationsBySource.Keys)
        {
            ((INotifyPropertyChanged)source).PropertyChanged -= OnSourcePropertyChanged;
        }

        registrationsBySource.Clear();
        registrations.Clear();
    }
}

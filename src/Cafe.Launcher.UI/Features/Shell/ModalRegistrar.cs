using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Input;
using Cafe.Launcher.UI.ViewModels;

namespace Cafe.Launcher.UI.Features.Shell;

/// <summary>
/// 单个模态表面的注册记录：包含模态类型、可见性属性来源、栈内展示内容以及 Escape 键分发的命令。
/// 以单一声明取代过去分散在 <c>ShellLifecycle</c> 中的监听、按键分发与映射逻辑。
/// </summary>
internal sealed record ModalRegistration(
    ModalKind Kind,
    INotifyPropertyChanged Source,
    string VisibilityPropertyName,
    Func<bool> IsVisible,
    IModalContentViewModel Content,
    ICommand EscapeCommand);

/// <summary>
/// 根据注册表驱动模态宿主栈：可见性属性翻转时自动打开或关闭对应模态，
/// 按下 Escape 时将命令分发给栈顶条目。仅监听已注册的可见性属性本身，
/// 避免同一来源的其他属性变化误将下层模态重新拉起至栈顶。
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

    /// <summary>执行为 <paramref name="kind"/> 注册的 Escape 命令；未注册时返回 <see langword="false"/>。</summary>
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

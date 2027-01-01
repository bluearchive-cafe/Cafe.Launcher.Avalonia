using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>按实际打开顺序维护当前处于打开状态的模态条目栈。</summary>
internal sealed partial class ModalHostViewModel : ObservableObject
{
    private readonly ObservableCollection<ModalEntry> entries = [];

    /// <summary>获取从栈底到栈顶排列的已打开模态条目列表。</summary>
    public IReadOnlyList<ModalEntry> Entries => entries;

    /// <summary>获取最近打开（位于栈顶）的模态条目。</summary>
    public ModalEntry? Top => entries.Count == 0 ? null : entries[^1];

    /// <summary>获取当前是否至少打开了一个模态界面。</summary>
    public bool HasEntries => entries.Count != 0;

    /// <summary>获取主窗口底层内容是否为当前活动交互层。</summary>
    public bool IsBaseLayerInteractive => Top is null;

    // 查看任务结果只能逐层请求关闭这些普通面板，决策与执行中的流程必须留在原位。
    internal bool CanRevealTask => entries.All(entry => entry.Kind is ModalKind.Settings or ModalKind.ResourcePanel
        or ModalKind.LogViewer or ModalKind.LogExport or ModalKind.PlayTimeReport);

    /// <summary>获取设置浮层是否为当前活动交互层。</summary>
    public bool IsSettingsInteractive => Top?.Kind == ModalKind.Settings;

    /// <summary>获取资源面板是否为当前活动交互层。</summary>
    public bool IsResourcePanelInteractive => Top?.Kind == ModalKind.ResourcePanel;

    /// <summary>获取日志查看器是否为当前活动交互层。</summary>
    public bool IsLogViewerInteractive => Top?.Kind == ModalKind.LogViewer;
    public bool IsErrorDetailsInteractive => Top?.Kind == ModalKind.ErrorDetails;

    /// <summary>获取日志导出对话框是否为当前活动交互层。</summary>
    public bool IsLogExportInteractive => Top?.Kind == ModalKind.LogExport;

    /// <summary>获取游玩时长报告面板是否为当前活动交互层。</summary>
    public bool IsPlayTimeReportInteractive => Top?.Kind == ModalKind.PlayTimeReport;

    /// <summary>获取首次启动向导是否为当前活动交互层。</summary>
    public bool IsSetupWizardInteractive => Top?.Kind == ModalKind.SetupWizard;

    /// <summary>打开指定类型的模态界面，或将已打开的同类型模态移至栈顶。</summary>
    public void Open(ModalKind kind, IModalContentViewModel content)
    {
        if (Top is { } top && top.Kind == kind && Equals(top.Content, content))
        {
            return;
        }

        Close(kind);
        entries.Add(new ModalEntry(kind, content));
        NotifyStackChanged();
    }

    /// <summary>在指定类型的模态界面处于打开状态时将其关闭。</summary>
    public void Close(ModalKind kind)
    {
        var entry = entries.FirstOrDefault(item => item.Kind == kind);
        if (entry is null)
        {
            return;
        }

        entries.Remove(entry);
        NotifyStackChanged();
    }

    private void NotifyStackChanged()
    {
        OnPropertyChanged(nameof(Entries));
        OnPropertyChanged(nameof(Top));
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(IsBaseLayerInteractive));
        OnPropertyChanged(nameof(IsSettingsInteractive));
        OnPropertyChanged(nameof(IsResourcePanelInteractive));
        OnPropertyChanged(nameof(IsLogViewerInteractive));
        OnPropertyChanged(nameof(IsErrorDetailsInteractive));
        OnPropertyChanged(nameof(IsLogExportInteractive));
        OnPropertyChanged(nameof(IsPlayTimeReportInteractive));
        OnPropertyChanged(nameof(IsSetupWizardInteractive));
    }
}

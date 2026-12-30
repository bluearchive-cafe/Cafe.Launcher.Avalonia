using System;
using System.Collections.Generic;
using System.Linq;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>由 <see cref="LauncherRemoteState"/> 载荷映射得到的远端内容呈现集合。</summary>
internal sealed record MappedRemoteContent(
    bool? BannerIsLooping,
    int? BannerIntervalMs,
    IReadOnlyList<RemoteContentItem> BannerItems,
    IReadOnlyList<BannerDot> BannerDots,
    IReadOnlyList<NewsCategory> NewsCategories,
    IReadOnlyList<RemoteContentItem> SocialMediaItems,
    string NoticeText);

/// <summary>
/// 将 <see cref="LauncherRemoteState"/> 载荷纯函数式映射为呈现条目（横幅、资讯、公告、社媒链接），
/// 并提供 URL 协议白名单净化与格式化辅助方法。
/// </summary>
internal static class RemoteContentMapper
{
    private const int MaxItemsPerCategory = 50;

    /// <summary>将远端状态载荷映射为经过安全净化的呈现模型集合。</summary>
    public static MappedRemoteContent Map(LauncherRemoteState remote, LocalizationService localizer)
    {
        bool? bannerIsLooping = null;
        int? bannerIntervalMs = null;
        var bannerItems = new List<RemoteContentItem>();
        var bannerDots = new List<BannerDot>();

        var operations = remote.OperationsResource;
        if (operations?.OperationsResourceOpen == true)
        {
            bannerIsLooping = operations.BannerLoop;
            bannerIntervalMs = operations.TimeInterval > 0 ? operations.TimeInterval * 1000 : 5000;

            foreach (var item in operations.OperationsBannerList)
            {
                bannerItems.Add(new RemoteContentItem
                {
                    Title = localizer.T(LocalizationKeys.Banner),
                    Subtitle = SanitizeImageUrl(item.BannerImg),
                    Url = SanitizeLinkUrl(item.JumpUrl),
                    ImageUrl = SanitizeImageUrl(item.BannerImg)
                });
            }

            for (var i = 0; i < bannerItems.Count; i++)
            {
                bannerDots.Add(new BannerDot
                {
                    Index = i,
                    AccessibleName = localizer.F(LocalizationKeys.CarouselPage, i + 1, bannerItems.Count),
                    IsActive = i == 0
                });
            }
        }

        var newsCategories = new List<NewsCategory>();
        if (operations?.NewsList?.Code == 0)
        {
            foreach (var item in operations.NewsList.Data?.News ?? [])
            {
                var category = new NewsCategory { Label = item.TypeLabel ?? "" };
                foreach (var row in item.Rows.Take(MaxItemsPerCategory))
                {
                    category.Items.Add(new RemoteContentItem
                    {
                        Title = row.Title ?? "",
                        Subtitle = FormatUnixMilliseconds(row.PublishTime, null),
                        Url = SanitizeLinkUrl(row.Link)
                    });
                }

                if (category.Items.Count > 0)
                {
                    newsCategories.Add(category);
                }
            }
        }

        foreach (var noticeType in operations?.NoticeList ?? [])
        {
            var category = new NewsCategory { Label = noticeType.NoticeType ?? "" };
            foreach (var notice in noticeType.NoticeDetailList.Take(MaxItemsPerCategory))
            {
                category.Items.Add(new RemoteContentItem
                {
                    Title = notice.NoticeTitle ?? "",
                    Subtitle = notice.NoticeTime ?? "",
                    Url = SanitizeLinkUrl(notice.JumpUrl)
                });
            }

            if (category.Items.Count > 0)
            {
                newsCategories.Add(category);
            }
        }

        var socialMediaItems = new List<RemoteContentItem>();
        var social = remote.SocialMediaResource;
        if (social?.SocialMediaResourceOpen == true)
        {
            foreach (var item in social.SocialMediaResourceList)
            {
                socialMediaItems.Add(new RemoteContentItem
                {
                    Title = item.SocialMediaChannel ?? "",
                    Subtitle = string.IsNullOrWhiteSpace(item.QrImg)
                        ? SanitizeLinkUrl(item.JumpUrl)
                        : SanitizeImageUrl(item.QrImg),
                    Url = SanitizeLinkUrl(item.JumpUrl),
                    ImageUrl = SanitizeImageUrl(item.QrImg),
                    SocialIconKind = ResolveSocialIconKind(item.SocialMediaChannel)
                });
            }
        }

        if (social?.ContactCustomerComplaint == true)
        {
            socialMediaItems.Add(new RemoteContentItem
            {
                Title = localizer.T(LocalizationKeys.ContactCustomerSupport),
                Subtitle = ResolveContactSubtitle(social),
                Url = SanitizeLinkUrl(ResolveContactUrl(social)),
                SocialIconKind = "Headset"
            });
        }

        var noticeText = remote.BaseConfig?.NoticePopOpen == true
            ? remote.BaseConfig.NoticeContent ?? ""
            : "";

        return new MappedRemoteContent(
            bannerIsLooping,
            bannerIntervalMs,
            bannerItems,
            bannerDots,
            newsCategories,
            socialMediaItems,
            noticeText);
    }

    /// <summary>
    /// 远端内容 URL 直接来自运营 API，仅允许白名单内的绝对协议进入 UI，避免下游触发非 Web 协议处理器
    /// （<see cref="ExternalLinkService"/> 亦维护独立白名单作纵深防御）。
    /// 链接目标遵循外链策略（http/https/mailto）；图片目标仅用于下载，限制为 http/https。
    /// </summary>
    public static string SanitizeLinkUrl(string? value) =>
        SanitizeUrl(value, scheme => scheme is "http" or "https" or "mailto");

    /// <summary>净化远端图片 URL，仅允许绝对 http/https 协议。</summary>
    public static string SanitizeImageUrl(string? value) =>
        SanitizeUrl(value, scheme => scheme is "http" or "https");

    private static string SanitizeUrl(string? value, Func<string, bool> isSchemeAllowed)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && isSchemeAllowed(uri.Scheme)
                ? value
                : "";
    }

    /// <summary>将毫秒级 Unix 时间戳格式化为本地 yyyy/MM/dd 日期，并按需附加分类前缀。</summary>
    public static string FormatUnixMilliseconds(long value, string? typeLabel)
    {
        var prefix = string.IsNullOrWhiteSpace(typeLabel) ? "" : $"{typeLabel} | ";
        if (value <= 0)
        {
            return prefix.TrimEnd(' ', '|');
        }

        try
        {
            var date = DateTimeOffset.FromUnixTimeMilliseconds(value).LocalDateTime;
            return $"{prefix}{date:yyyy/MM/dd}";
        }
        catch (ArgumentOutOfRangeException)
        {
            return prefix.TrimEnd(' ', '|');
        }
    }

    /// <summary>根据社媒渠道名称解析对应的 Material 图标种类名称。</summary>
    public static string ResolveSocialIconKind(string? channelName)
    {
        if (string.IsNullOrWhiteSpace(channelName))
        {
            return "Link";
        }

        var name = channelName.ToLowerInvariant();
        if (name.Contains("twitter") || string.Equals(name, "x", StringComparison.Ordinal)) return "Twitter";
        if (name.Contains("youtube")) return "Youtube";
        if (name.Contains("discord")) return "Discord";
        if (name.Contains("line")) return "Chat";
        if (name.Contains("公式") || name.Contains("official") || name.Contains("website")) return "Web";
        if (name.Contains("niconico") || name.Contains("ニコ")) return "Television";
        if (name.Contains("pixiv")) return "Palette";
        if (name.Contains("forum") || name.Contains("コミュ")) return "Forum";
        if (name.Contains("mail") || name.Contains("メール")) return "Email";
        if (name.Contains("instagram")) return "Instagram";
        if (name.Contains("facebook")) return "Facebook";
        if (name.Contains("tiktok")) return "MusicNote";
        return "Link";
    }

    /// <summary>解析已配置客服渠道的展示副标题。</summary>
    public static string ResolveContactSubtitle(SocialMediaResourceResponse social)
    {
        return social.ContactCustomerComplaintType switch
        {
            0 => social.WebCustomerComplaintUrl ?? "",
            1 => social.AiHelpCustomerComplaint?.AihelpDomain ?? "",
            _ => social.MailCustomerComplaintUrl ?? ""
        };
    }

    /// <summary>解析已配置客服渠道的可跳转 URL。</summary>
    public static string ResolveContactUrl(SocialMediaResourceResponse social)
    {
        return social.ContactCustomerComplaintType switch
        {
            0 => social.WebCustomerComplaintUrl ?? "",
            1 => "",
            _ => string.IsNullOrWhiteSpace(social.MailCustomerComplaintUrl)
                ? ""
                : $"mailto:{social.MailCustomerComplaintUrl}"
        };
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Cafe.Launcher.Core.Models;
using Cafe.Launcher.UI.Constants;
using Cafe.Launcher.UI.Models;
using Cafe.Launcher.UI.Services;

namespace Cafe.Launcher.UI.ViewModels;

/// <summary>Projected presentation items produced from a <see cref="LauncherRemoteState"/> payload.</summary>
internal sealed record MappedRemoteContent(
    bool? BannerIsLooping,
    int? BannerIntervalMs,
    IReadOnlyList<RemoteContentItem> BannerItems,
    IReadOnlyList<BannerDot> BannerDots,
    IReadOnlyList<NewsCategory> NewsCategories,
    IReadOnlyList<RemoteContentItem> SocialMediaItems,
    string NoticeText);

/// <summary>
/// Pure payload mapper from <see cref="LauncherRemoteState"/> into presentation items
/// (banners, news, notices, social links) along with URL sanitization and formatting helpers.
/// </summary>
internal static class RemoteContentMapper
{
    private const int MaxItemsPerCategory = 50;

    /// <summary>Maps a remote state payload into sanitized presentation models.</summary>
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
    /// Remote content URLs come straight from the operations API; only whitelisted
    /// absolute schemes may reach the UI so nothing can trigger non-web handlers
    /// downstream. ExternalLinkService keeps its own whitelist as defense in depth.
    /// Link targets follow the ExternalLinkService policy (http/https/mailto);
    /// image targets are download-only and restricted to http/https.
    /// </summary>
    public static string SanitizeLinkUrl(string? value) =>
        SanitizeUrl(value, scheme => scheme is "http" or "https" or "mailto");

    /// <summary>Sanitizes a remote image URL to allow only absolute http/https schemes.</summary>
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

    /// <summary>Formats a Unix timestamp in milliseconds as a local yyyy/MM/dd date with an optional category prefix.</summary>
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

    /// <summary>Resolves the Material icon kind string for a social media channel name.</summary>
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

    /// <summary>Resolves the display subtitle for the configured customer support channel.</summary>
    public static string ResolveContactSubtitle(SocialMediaResourceResponse social)
    {
        return social.ContactCustomerComplaintType switch
        {
            0 => social.WebCustomerComplaintUrl ?? "",
            1 => social.AiHelpCustomerComplaint?.AihelpDomain ?? "",
            _ => social.MailCustomerComplaintUrl ?? ""
        };
    }

    /// <summary>Resolves the navigable URL for the configured customer support channel.</summary>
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

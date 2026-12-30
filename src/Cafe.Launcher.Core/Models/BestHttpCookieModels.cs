using System;
using System.Collections.Generic;
using System.Text;

namespace Cafe.Launcher.Core.Models;

public sealed record BestHttpCookieLibrary(
    int Version,
    IReadOnlyList<BestHttpCookie> Cookies);

public sealed record BestHttpCookie(
    int Version,
    string Name,
    string Value,
    DateTime Date,
    DateTime LastAccess,
    DateTime Expires,
    long MaxAge,
    bool IsSession,
    string Domain,
    string Path,
    bool IsSecure,
    bool IsHttpOnly)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Version = ");
        builder.Append(Version);
        builder.Append(", Name = ");
        builder.Append(Name);
        builder.Append(", Value = [REDACTED], Date = ");
        builder.Append(Date);
        builder.Append(", LastAccess = ");
        builder.Append(LastAccess);
        builder.Append(", Expires = ");
        builder.Append(Expires);
        builder.Append(", MaxAge = ");
        builder.Append(MaxAge);
        builder.Append(", IsSession = ");
        builder.Append(IsSession);
        builder.Append(", Domain = ");
        builder.Append(Domain);
        builder.Append(", Path = ");
        builder.Append(Path);
        builder.Append(", IsSecure = ");
        builder.Append(IsSecure);
        builder.Append(", IsHttpOnly = ");
        builder.Append(IsHttpOnly);
        return true;
    }
}

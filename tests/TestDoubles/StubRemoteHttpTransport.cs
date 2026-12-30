using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.UI.Helpers;
using Cafe.Launcher.UI.Services;
using Cafe.Launcher.Core.Services;
using Cafe.Launcher.Core.Helpers;

namespace Cafe.Launcher.Testing;

/// <summary>
/// 可编排响应的 <see cref="IRemoteHttpTransport"/> 测试替身。按请求 URI 通过 <see cref="Responder"/>
/// 解析结果：返回 JSON 字符串时会使用调用方传入的源生成元数据反序列化，以持续验证线缆契约（字段大小写与结构）；
/// 已构造好的目标类型 <c>T</c> 实例直接透传；<see cref="Exception"/> 直接抛出；
/// 流请求中 <see cref="RemoteBody"/> 直接返回，<c>byte[]</c> 或 <c>string</c> 包装为 <see cref="RemoteBody"/>。
/// 所有请求 URI 均记录在 <see cref="RequestedUris"/> 中。
/// </summary>
public sealed class StubRemoteHttpTransport : IRemoteHttpTransport
{
    public StubRemoteHttpTransport(Func<Uri, object?>? responder = null)
    {
        Responder = responder ?? (_ => null);
    }

    public Func<Uri, object?> Responder { get; set; }

    public List<Uri> RequestedUris { get; } = [];

    public Task<T?> GetJsonAsync<T>(
        Uri uri,
        JsonTypeInfo<T> jsonTypeInfo,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RequestedUris.Add(uri);
        return Task.FromResult(Resolve(Responder(uri), jsonTypeInfo));
    }

    public Task<RemoteBody> GetStreamAsync(
        Uri uri,
        RemoteRequestOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        RequestedUris.Add(uri);
        var body = Responder(uri) switch
        {
            Exception reason => throw reason,
            RemoteBody remoteBody => remoteBody,
            byte[] bytes => CreateStream(bytes),
            string text => CreateStream(Encoding.UTF8.GetBytes(text)),
            var unexpected => throw new InvalidOperationException(
                $"Stub transport cannot build a stream from {unexpected?.GetType().Name ?? "null"}.")
        };
        return Task.FromResult(body);
    }

    private static RemoteBody CreateStream(byte[] bytes) =>
        new(new MemoryStream(bytes), bytes.LongLength);

    private static T? Resolve<T>(object? outcome, JsonTypeInfo<T> jsonTypeInfo) => outcome switch
    {
        null => default,
        Exception reason => throw reason,
        T typed => typed,
        string json => JsonSerializer.Deserialize(json, jsonTypeInfo),
        _ => throw new InvalidOperationException(
            $"Stub transport outcome type {outcome.GetType().Name} cannot produce {typeof(T).Name}.")
    };
}

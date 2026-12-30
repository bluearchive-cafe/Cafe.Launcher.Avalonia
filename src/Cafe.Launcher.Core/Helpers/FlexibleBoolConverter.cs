using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cafe.Launcher.Core.Helpers;

/// <summary>
/// 面向 <see cref="bool"/> 的 <see cref="JsonConverter{T}"/>，同时支持读取 JSON 布尔值
/// （<c>true</c> / <c>false</c>）与 JSON 数值（<c>0</c> → <c>false</c>，非零 → <c>true</c>）。
/// </summary>
/// <remarks>
/// 部分上游接口会以整数 0/1 而非 true/false 表示布尔字段，直接反序列化到 <see cref="bool"/>
/// 属性时会抛出 <see cref="JsonException"/>。
/// </remarks>
internal sealed class FlexibleBoolConverter : JsonConverter<bool>
{
    // JsonConverterAttribute 通过公共无参构造器激活；类型本身不需要跨程序集可见。
    public FlexibleBoolConverter() { }

    public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.Number => reader.GetInt64() != 0,
            _ => throw new JsonException(
                $"Expected boolean or number, got {reader.TokenType}.")
        };
    }

    public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options)
    {
        writer.WriteBooleanValue(value);
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dagline;

/// <summary>
/// The serializer settings of a journal's lines, generated at build time so that the package stays safe to trim.
/// Only <see cref="JournalFile"/> uses it.
/// </summary>
/// <remarks>
/// <para>
/// No name in a line is derived from C#. Each member's name is pinned on its record with
/// <see cref="JsonPropertyNameAttribute"/>, and each stored value of the three enums the entries hold is pinned by its converter here:
/// <see cref="NodeStatusNames"/>, <see cref="FailureKindNames"/> and <see cref="RunOutcomeNames"/>. The camel-case policy decides no
/// name, so renaming a C# member never changes the file. A new member or enum value gets its explicit name when it is added.
/// </para>
/// <para>
/// Reading refuses a line that lacks a member its entry needs, or gives <see langword="null"/> for one that is not nullable, with a
/// <see cref="JsonException"/>, so that such a line is unreadable like any other and never reaches the fold.
/// </para>
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    Converters = [typeof(NodeStatusNames), typeof(FailureKindNames), typeof(RunOutcomeNames)])]
[JsonSerializable(typeof(JournalEntry))]
internal sealed partial class JournalJson : JsonSerializerContext;

/// <summary>
/// Stores each value of an enum in a journal line under the name pinned for it, so that renaming the C# member never changes the file.
/// </summary>
/// <remarks>
/// Writing a value with no pinned name is a fault in Dagline and throws <see cref="InvalidOperationException"/>. Reading takes a
/// pinned name first, then reads as <see cref="JsonStringEnumConverter{TEnum}"/> does, so a number, or a name in another case, reads
/// as it always has, and what that converter refuses is a <see cref="JsonException"/>.
/// </remarks>
/// <typeparam name="TEnum">The enum whose values are stored.</typeparam>
/// <param name="names">The pinned name of every value of <typeparamref name="TEnum"/>.</param>
internal abstract class JournalEnumConverter<TEnum>(IReadOnlyDictionary<TEnum, string> names) : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private readonly (TEnum Value, JsonEncodedText Name)[] _names =
        [.. names.Select(pinned => (pinned.Key, JsonEncodedText.Encode(pinned.Value)))];

    private JsonConverter<TEnum>? _asItAlwaysRead;

    /// <inheritdoc/>
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.String)
        {
            // Matching the encoded bytes holds because no pinned name has a character JSON escapes.
            foreach (var (value, name) in _names)
            {
                if (reader.ValueTextEquals(name.EncodedUtf8Bytes))
                {
                    return value;
                }
            }
        }

        _asItAlwaysRead ??= (JsonConverter<TEnum>)new JsonStringEnumConverter<TEnum>().CreateConverter(typeToConvert, options);
        return _asItAlwaysRead.Read(ref reader, typeToConvert, options);
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
    {
        foreach (var (pinned, name) in _names)
        {
            if (EqualityComparer<TEnum>.Default.Equals(pinned, value))
            {
                writer.WriteStringValue(name);
                return;
            }
        }

        throw new InvalidOperationException($"The {typeof(TEnum).Name} value {value} has no name pinned in the journal format.");
    }
}

/// <summary>The stored name of each <see cref="NodeStatus"/>.</summary>
internal sealed class NodeStatusNames() : JournalEnumConverter<NodeStatus>(
    new Dictionary<NodeStatus, string>
    {
        [NodeStatus.Pending] = "Pending",
        [NodeStatus.Ready] = "Ready",
        [NodeStatus.Running] = "Running",
        [NodeStatus.Succeeded] = "Succeeded",
        [NodeStatus.Failed] = "Failed",
        [NodeStatus.Blocked] = "Blocked",
        [NodeStatus.Cancelled] = "Cancelled",
    });

/// <summary>The stored name of each <see cref="FailureKind"/>.</summary>
internal sealed class FailureKindNames() : JournalEnumConverter<FailureKind>(
    new Dictionary<FailureKind, string>
    {
        [FailureKind.Reported] = "Reported",
        [FailureKind.Unexpected] = "Unexpected",
    });

/// <summary>
/// The stored name of each <see cref="RunOutcome"/>. A run never writes <see cref="RunOutcome.Unrecorded"/>: its name is here so
/// that a line giving it reads as that value, which <see cref="RunEndedEntry.IsOneARunRecords"/> refuses.
/// </summary>
internal sealed class RunOutcomeNames() : JournalEnumConverter<RunOutcome>(
    new Dictionary<RunOutcome, string>
    {
        [RunOutcome.Complete] = "Complete",
        [RunOutcome.Incomplete] = "Incomplete",
        [RunOutcome.Stopped] = "Stopped",
        [RunOutcome.Unrecorded] = "Unrecorded",
    });

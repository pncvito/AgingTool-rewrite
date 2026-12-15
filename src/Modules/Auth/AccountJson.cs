using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AgingTool.Shared.Contracts.Auth;

namespace AgingTool.Modules.Auth;

/// <summary>
/// Serializer for <c>Data/Auth/accounts.json</c> only.
/// The file is a JSON array. Role is stored as text (<c>Operator</c>, <c>Engineer</c>, <c>Admin</c>)
/// because the reference accounts file writes that enum as text. Numbers are still accepted on read.
/// Shared <c>JsonOptions</c> stay numeric so <c>BurnIn.json</c> is unchanged.
/// </summary>
internal static class AccountJson
{
    internal static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.Converters.Add(new AccountRoleJsonConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

/// <summary>Text role for accounts.json. Not registered on the shared JSON options.</summary>
internal sealed class AccountRoleJsonConverter : JsonConverter<UserRole>
{
    public override UserRole Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var text = reader.GetString();
            if (Enum.TryParse<UserRole>(text, ignoreCase: true, out var named) && Enum.IsDefined(named))
            {
                return named;
            }
        }
        else if (reader.TokenType == JsonTokenType.Number
            && reader.TryGetInt32(out var number)
            && Enum.IsDefined(typeof(UserRole), number))
        {
            return (UserRole)number;
        }

        throw new JsonException("账号角色无法识别。");
    }

    public override void Write(Utf8JsonWriter writer, UserRole value, JsonSerializerOptions options)
    {
        if (Enum.IsDefined(value))
        {
            writer.WriteStringValue(value.ToString());
            return;
        }

        writer.WriteNumberValue((int)value);
    }
}

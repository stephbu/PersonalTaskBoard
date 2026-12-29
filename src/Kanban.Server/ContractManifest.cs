using ModelContextProtocol.Protocol;
namespace Kanban.Server;

internal static class ContractManifest {
    public const string Version="3";
    public const string MetadataKey="com.personaltaskboard/application-contract";
    public const string SchemaSha256 = "7c54030dac8e22c33bf9cad1d219a80ef50a5ed7119c209575c0056cfa0cbbbc";
    public static T Stamp<T>(T result)where T:Result {
        result.Meta??=new();result.Meta[MetadataKey]=Version;return result;
    }
}

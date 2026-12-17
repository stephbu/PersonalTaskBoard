using ModelContextProtocol.Protocol;
namespace Kanban.Server;

internal static class ContractManifest {
    public const string Version="2";
    public const string MetadataKey="com.personaltaskboard/application-contract";
    public const string SchemaSha256 = "2cd83cd792fbdd6a5395b436d0637113b09af0cf65a8022666484b3c58235204";
    public static T Stamp<T>(T result)where T:Result {
        result.Meta??=new();result.Meta[MetadataKey]=Version;return result;
    }
}

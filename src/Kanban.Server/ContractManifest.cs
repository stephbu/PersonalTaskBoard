using ModelContextProtocol.Protocol;
namespace Kanban.Server;

internal static class ContractManifest {
    public const string Version="2";
    public const string MetadataKey="com.personaltaskboard/application-contract";
    public const string SchemaSha256 = "cdd55d90da2be403e742c144d7752e94692767bd17302cc4d2870ba785f74530";
    public static T Stamp<T>(T result)where T:Result {
        result.Meta??=new();result.Meta[MetadataKey]=Version;return result;
    }
}

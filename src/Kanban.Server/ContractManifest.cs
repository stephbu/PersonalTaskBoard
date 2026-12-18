using ModelContextProtocol.Protocol;
namespace Kanban.Server;

internal static class ContractManifest {
    public const string Version="2";
    public const string MetadataKey="com.personaltaskboard/application-contract";
    public const string SchemaSha256 = "764ba78e63ed7f6fd01b3304082e96546c3a2d55ed41029f36ed2f15d03f987c";
    public static T Stamp<T>(T result)where T:Result {
        result.Meta??=new();result.Meta[MetadataKey]=Version;return result;
    }
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

// Response-shape checks for the vocabulary used by our OpenAPI response schemas.
// This is deliberately not a general JSON Schema validator. Unknown assertions fail closed.
internal sealed class OpenApiResponseAssertions(JsonElement contract) {
    public async Task<JsonElement> Check(HttpResponseMessage response,string method,string route,int status=200) {
        using(response) {
            if((int)response.StatusCode!=status)throw new InvalidOperationException($"{method} {route}: expected {status}, got {(int)response.StatusCode}");
            var operation=contract.GetProperty("paths").GetProperty(route).GetProperty(method.ToLowerInvariant());
            var specification=Resolve(operation.GetProperty("responses").GetProperty(status.ToString(CultureInfo.InvariantCulture)));
            if(!specification.TryGetProperty("content",out var content))return default;
            if(response.Content.Headers.ContentType?.MediaType!="application/json")throw new InvalidOperationException(route+": expected JSON");
            using var payload=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Validate(payload.RootElement,content.GetProperty("application/json").GetProperty("schema"),route);
            return payload.RootElement.Clone();
        }
    }
    JsonElement Resolve(JsonElement schema) {
        if(!schema.TryGetProperty("$ref",out var reference))return schema;
        var target=contract;
        foreach(var segment in reference.GetString()![2..].Split('/'))target=target.GetProperty(segment);
        return Resolve(target);
    }
    public void Validate(JsonElement value,JsonElement schema,string path) {
        schema=Resolve(schema);
        foreach(var property in schema.EnumerateObject())
            if(property.Name is not ("type" or "properties" or "required" or "items" or "enum" or "const" or "anyOf" or
                "minLength" or "maxLength" or "minItems" or "maxItems" or "pattern" or "format" or "description" or "readOnly" or "default" or "example"))
                throw new InvalidOperationException("Unsupported response assertion: "+property.Name);
        void Require(bool condition,string rule) {if(!condition)throw new InvalidOperationException(path+": "+rule);}
        if(schema.TryGetProperty("type",out var type)) {
            var kind=value.ValueKind switch {
                JsonValueKind.Object=>"object",JsonValueKind.Array=>"array",JsonValueKind.String=>"string",
                JsonValueKind.Number=>"number",JsonValueKind.True or JsonValueKind.False=>"boolean",JsonValueKind.Null=>"null",_=>"undefined"
            };
            bool Matches(JsonElement t)=>t.GetString()==kind || t.GetString()=="integer"&&kind=="number"&&value.TryGetInt64(out _);
            Require(type.ValueKind==JsonValueKind.Array?type.EnumerateArray().Any(Matches):Matches(type),"wrong JSON type");
        }
        if(schema.TryGetProperty("enum",out var choices))Require(choices.EnumerateArray().Any(v=>JsonElement.DeepEquals(v,value)),"unknown enum value");
        if(schema.TryGetProperty("const",out var constant))Require(JsonElement.DeepEquals(constant,value),"wrong constant");
        if(schema.TryGetProperty("anyOf",out var alternatives)) {
            var valid=false;
            foreach(var alternative in alternatives.EnumerateArray()) {
                try {Validate(value,alternative,path);valid=true;break;} catch(InvalidOperationException) { }
            }
            Require(valid,"no matching alternative");
        }
        if(value.ValueKind==JsonValueKind.Object) {
            if(schema.TryGetProperty("required",out var required))
                foreach(var key in required.EnumerateArray())Require(value.TryGetProperty(key.GetString()!,out _),"missing "+key.GetString());
            if(schema.TryGetProperty("properties",out var properties))
                foreach(var property in properties.EnumerateObject())
                    if(value.TryGetProperty(property.Name,out var child))Validate(child,property.Value,path+"."+property.Name);
        }
        if(value.ValueKind==JsonValueKind.Array) {
            if(schema.TryGetProperty("minItems",out var min))Require(value.GetArrayLength()>=min.GetInt32(),"too few items");
            if(schema.TryGetProperty("maxItems",out var max))Require(value.GetArrayLength()<=max.GetInt32(),"too many items");
            if(schema.TryGetProperty("items",out var item))foreach(var child in value.EnumerateArray())Validate(child,item,path+"[]");
        }
        if(value.ValueKind==JsonValueKind.String) {
            var text=value.GetString()!;
            if(schema.TryGetProperty("minLength",out var min))Require(text.EnumerateRunes().Count()>=min.GetInt32(),"too short");
            if(schema.TryGetProperty("maxLength",out var max))Require(text.EnumerateRunes().Count()<=max.GetInt32(),"too long");
            if(schema.TryGetProperty("pattern",out var pattern))Require(Regex.IsMatch(text,pattern.GetString()!,RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)),"pattern mismatch");
            if(schema.TryGetProperty("format",out var format))Require(format.GetString() switch {
                "date-time"=>DateTimeOffset.TryParse(text,CultureInfo.InvariantCulture,DateTimeStyles.None,out _),
                "uuid"=>Guid.TryParseExact(text,"D",out _),"uri"=>Uri.TryCreate(text,UriKind.Absolute,out _),
                "email"=>text.Contains('@'),_=>throw new InvalidOperationException("Unsupported string format")
            },"invalid format");
        }
    }
    public void NegativeChecks() {
        foreach(var sample in new[]{
            ("Card","{}"),("StoredBehavior","{\"mode\":\"unknown\",\"hours\":null,\"revision\":{}}"),
            ("StoredBehavior","{\"mode\":\"disabled\",\"hours\":\"wrong type\",\"revision\":{}}"),
            ("Revision","\"MCP string is not an HTTP revision object\"")}) {
            using var value=JsonDocument.Parse(sample.Item2);
            var rejected=false;
            try {Validate(value.RootElement,contract.GetProperty("components").GetProperty("schemas").GetProperty(sample.Item1),"negative");}
            catch(InvalidOperationException){rejected=true;}
            if(!rejected)throw new InvalidOperationException("Response assertion missed malformed "+sample.Item1);
        }
        Console.WriteLine("PASS response assertions reject missing fields, wrong enums/types and wrong revision representation");
    }
}

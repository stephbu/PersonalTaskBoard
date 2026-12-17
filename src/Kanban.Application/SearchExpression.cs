using System.Text;
namespace Kanban.Application;

public sealed record SearchTerms(string Text,string[] Tags,string[] States,string[] AssignedTo);
public static class SearchExpression {
    // Quoted values allow spaces. Unknown prefixes remain literal text; no executable query language.
    public static SearchTerms Parse(string expression) {
        if(expression.Length>1000 || expression.Any(char.IsControl))throw new ArgumentException("Invalid search");
        var words=new List<string>();var tags=new List<string>();var states=new List<string>();var owners=new List<string>();var at=0;var tokens=0;
        while(at<expression.Length) {
            while(at<expression.Length&&char.IsWhiteSpace(expression[at]))at++;
            if(at==expression.Length)break;
            if(++tokens>50)throw new ArgumentException("Too many search terms");
            var prefix="";
            foreach(var candidate in new[]{"tag:","state:","assignedto:"})if(expression.AsSpan(at).StartsWith(candidate,StringComparison.OrdinalIgnoreCase)){prefix=candidate;at+=candidate.Length;break;}
            var value=new StringBuilder();
            if(at<expression.Length&&expression[at]=='"') {
                at++;var closed=false;
                while(at<expression.Length) {
                    var c=expression[at++];if(c=='"'){closed=true;break;}
                    if(c=='\\'&&at<expression.Length&&expression[at] is '"' or '\\')c=expression[at++];
                    value.Append(c);
                }
                if(!closed || at<expression.Length&&!char.IsWhiteSpace(expression[at]))throw new ArgumentException("Unclosed quoted search value");
            } else while(at<expression.Length&&!char.IsWhiteSpace(expression[at]))value.Append(expression[at++]);
            var term=value.ToString().Normalize(NormalizationForm.FormC);
            if(term.Length==0 || prefix.Length>0&&term.Length>200)throw new ArgumentException("Empty search value");
            switch(prefix){case "tag:":tags.Add(term);break;case "state:":states.Add(term);break;case "assignedto:":owners.Add(term);break;default:words.Add(term);break;}
        }
        return new(string.Join(' ',words),RoutingTags.Normalize(tags.ToArray()),states.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray(),owners.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }
}

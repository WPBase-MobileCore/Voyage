using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Voyage
{
    public sealed class Byline
    {
        public string Title="",Author="",Face="";
        public long Mid,Time;
    }
    public sealed class Block
    {
        public string Text;
        public string Image;
    }

    // Columns arrive as HTML, as an editor delta ({"ops":[…]}) or as opus paragraphs depending on their age.
    public static class Article
    {
        static readonly Regex Breaks=new Regex("<img\\b[^>]*>|</?(?:p|h[1-6]|li|ul|ol|blockquote|figure|figcaption|div|pre)\\b[^>]*>|<br\\s*/?>|<hr\\s*/?>",RegexOptions.IgnoreCase);
        static readonly Regex Source=new Regex("\\s(?:data-src|src)=[\"']([^\"']+)[\"']",RegexOptions.IgnoreCase);
        public static Byline Head(JToken article)
        {
            Func<string,string> find=path=>(article.SelectTokens(path).FirstOrDefault(t=>t is JValue && t.Type!=JTokenType.Null))?.ToString()??"";
            Func<string,string,string> either=(a,b)=>find(a)==""?find(b):find(a);
            var head=new Byline{
                Title=either("item.modules[*].module_title.text","title"),
                Author=either("item.modules[*].module_author.name","author.name"),
                Face=either("item.modules[*].module_author.face","author.face")
            };
            long.TryParse(either("item.modules[*].module_author.mid","author.mid"),out head.Mid);
            long.TryParse(either("item.modules[*].module_author.pub_ts","publish_time"),out head.Time);
            return head;
        }
        public static List<Block> Read(JToken article)
        {
            var rows=new List<Block>();
            var content=(article.SelectToken("content") as JValue)?.ToString().Trim()??"";
            if(content.StartsWith("{"))
            {
                try {Delta(JObject.Parse(content),rows);}
                catch(Newtonsoft.Json.JsonException) {rows.Clear();}
            }
            else if(content!="")Html(content,rows);
            if(rows.Count==0)
                foreach(var p in article.SelectTokens("opus.content.paragraphs[*]").Concat(article.SelectTokens("item.modules[*].module_content.paragraphs[*]")))
                {
                    Say(rows,string.Concat(p.SelectTokens("text.nodes[*]").Select(n=>(string)n.SelectToken("word.words")??(string)n.SelectToken("rich.text")??"")));
                    foreach(var pic in p.SelectTokens("pic.pics[*].url"))Show(rows,(string)pic);
                }
            return rows;
        }
        static void Html(string html,List<Block> rows)
        {
            int at=0;
            var text=new StringBuilder();
            foreach(Match m in Breaks.Matches(html))
            {
                text.Append(html,at,m.Index-at);at=m.Index+m.Length;
                Say(rows,Plain(text.ToString()));text.Clear();
                if(!m.Value.StartsWith("<img",StringComparison.OrdinalIgnoreCase))continue;
                var src=Source.Match(m.Value);
                if(src.Success)Show(rows,WebUtility.HtmlDecode(src.Groups[1].Value));
            }
            Say(rows,Plain(html.Substring(at)));
        }
        static void Delta(JObject data,List<Block> rows)
        {
            var text=new StringBuilder();
            foreach(var op in data["ops"] as JArray??new JArray())
            {
                var insert=op["insert"];
                if(insert==null)continue;
                if(insert.Type==JTokenType.String)
                {
                    text.Append((string)insert);
                    var lines=text.ToString().Split('\n');
                    for(int i=0;i<lines.Length-1;i++)Say(rows,lines[i]);
                    text.Clear();text.Append(lines[lines.Length-1]);
                    continue;
                }
                var url=(string)insert.SelectTokens("$..url").FirstOrDefault();
                if(url==null)continue;
                Say(rows,text.ToString());text.Clear();Show(rows,url);
            }
            Say(rows,text.ToString());
        }
        static string Plain(string html)=>WebUtility.HtmlDecode(Regex.Replace(html,"<[^>]*>",""));
        static void Say(List<Block> rows,string text)
        {
            text=(text??"").Trim();
            if(text!="")rows.Add(new Block{Text=text});
        }
        static void Show(List<Block> rows,string url)
        {
            if(!string.IsNullOrEmpty(url))rows.Add(new Block{Image=url});
        }
    }
}

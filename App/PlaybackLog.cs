using System;
using System.IO;
using System.Text;
using Windows.Storage;

namespace Voyage
{
    internal static class PlaybackLog
    {
        static readonly object gate=new object();
        static volatile string context="idle";
        public static void State(string source,string codec,string state,int generation)
        {
            context="source="+source+" codec="+codec+" state="+state+" generation="+generation;
        }

        // Only internal labels, numeric codes and method names. Never serialize
        // Exception.Message, Data, request URIs, file names or argument values.
        public static void Write(string operation,Exception error)
        {
            try
            {
                var text=new StringBuilder();
                text.AppendLine(DateTime.UtcNow.ToString("o")+" "+context+" "+operation);
                for(int i=0;i<3 && error!=null;i++,error=error.InnerException)
                {
                    text.AppendLine(error.GetType().FullName+" 0x"+error.HResult.ToString("X8"));
                    foreach(var line in (error.StackTrace??"").Split('\n'))
                    {
                        int end=line.IndexOf('(');
                        if(end<1 || end>400)continue;
                        var method=line.Substring(0,end).Trim();
                        if(System.Text.RegularExpressions.Regex.IsMatch(method,@"^(?:at\s+)?[\w.<>+`$]+$"))
                            text.AppendLine(method);
                        if(text.Length>=6000)break;
                    }
                }
                lock(gate)
                {
                    var path=Path.Combine(ApplicationData.Current.LocalFolder.Path,"playback-errors.log");
                    if(File.Exists(path) && new FileInfo(path).Length>=128*1024)
                    {
                        File.Delete(path+".1");
                        File.Move(path,path+".1");
                    }
                    File.AppendAllText(path,text.ToString());
                }
            }
            catch(Exception) { /* A full or inaccessible LocalState must not mask the original error. */ }
        }
    }
}

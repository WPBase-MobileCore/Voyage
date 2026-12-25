using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.IO.Compression;

static class Contracts
{
    public static void Check(string file,string sdk)
    {
        using var buffer=new MemoryStream();
        if(file.EndsWith(".appx"))
        {
            using var archive=ZipFile.OpenRead(file);
            using var stream=archive.GetEntry("entrypoint/Voyage.exe").Open();
            stream.CopyTo(buffer);
        }
        else {using var stream=File.OpenRead(file);stream.CopyTo(buffer);}
        buffer.Position=0;
        using var app=new PEReader(buffer);
        using var win=new PEReader(File.OpenRead(sdk));
        var a=app.GetMetadataReader(MetadataReaderOptions.None);
        var w=win.GetMetadataReader(MetadataReaderOptions.None);
        string Type(MetadataReader md,EntityHandle h)
        {
            if(h.Kind==HandleKind.TypeReference)
            {
                var t=md.GetTypeReference((TypeReferenceHandle)h);return md.GetString(t.Namespace)+"."+md.GetString(t.Name);
            }
            if(h.Kind==HandleKind.TypeDefinition)
            {
                var t=md.GetTypeDefinition((TypeDefinitionHandle)h);return md.GetString(t.Namespace)+"."+md.GetString(t.Name);
            }
            return "";
        }
        int Level(CustomAttributeHandleCollection attrs)
        {
            int value=0;
            foreach(var item in attrs)
            {
                var at=w.GetCustomAttribute(item);
                var owner=at.Constructor.Kind==HandleKind.MemberReference?w.GetMemberReference((MemberReferenceHandle)at.Constructor).Parent:
                    (EntityHandle)w.GetMethodDefinition((MethodDefinitionHandle)at.Constructor).GetDeclaringType();
                if(!Type(w,owner).EndsWith(".ContractVersionAttribute"))continue;
                var blob=w.GetBlobReader(at.Value);blob.ReadUInt16();
                if(blob.RemainingBytes>6)
                {
                    string contract=blob.ReadSerializedString();
                    if(contract==null || !contract.Contains("UniversalApiContract"))continue;
                }
                value=Math.Max(value,blob.ReadInt32()>>16);
            }
            return value;
        }
        var types=w.TypeDefinitions.ToDictionary(h=>Type(w,h),h=>w.GetTypeDefinition(h));
        int control=Level(types["Windows.UI.Xaml.Controls.MediaPlayerElement"].GetCustomAttributes());
        Console.WriteLine("Control MediaPlayerElement v"+control);
        if(control<2)throw new InvalidDataException("negative control failed");
        int checkedCount=0;
        var alerts=new SortedSet<string>();
        foreach(var id in a.TypeReferences)
        {
            string name=Type(a,id);
            if(!types.TryGetValue(name,out var t))continue;
            checkedCount++;
            int version=Level(t.GetCustomAttributes());
            if(version>1)alerts.Add(name+" v"+version);
        }
        foreach(var id in a.MemberReferences)
        {
            var m=a.GetMemberReference(id);
            string name=Type(a,m.Parent),method=a.GetString(m.Name);
            if(!types.TryGetValue(name,out var t))continue;
            checkedCount++;
            foreach(var item in t.GetMethods())
            {
                var def=w.GetMethodDefinition(item);
                if(w.GetString(def.Name)!=method)continue;
                int version=Level(def.GetCustomAttributes());
                if(version>1)alerts.Add(name+"."+method+" v"+version);
            }
        }
        Console.WriteLine(file+" matched references "+checkedCount+" alerts "+alerts.Count);
        foreach(var warning in alerts)Console.WriteLine(warning);
        var gated=new[]{"Windows.Media.Core.CodecCategory v4","Windows.Media.Core.CodecInfo v4",
            "Windows.Media.Core.CodecKind v4","Windows.Media.Core.CodecQuery v4",
            "Windows.Media.Core.MediaStreamSource.set_MaxSupportedPlaybackRate v4"};
        if(checkedCount==0 || alerts.Except(gated).Any())throw new InvalidDataException("Review post-10240 contracts");
    }
}

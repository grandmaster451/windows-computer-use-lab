using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.IO;
class Import : ITypeLibImporterNotifySink {
    [DllImport("oleaut32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
    static extern void LoadTypeLibEx(string path,int mode,[MarshalAs(UnmanagedType.Interface)] out object lib);
    public void ReportEvent(ImporterEventKind k,int code,string msg){}
    public Assembly ResolveRef(object lib){return null;}
    static void Main(){
        object lib;
        LoadTypeLibEx(Path.Combine(Environment.SystemDirectory,"UIAutomationCore.dll"),2,out lib);
        var asm=new TypeLibConverter().ConvertTypeLibToAssembly(lib,"InteropLab.dll",TypeLibImporterFlags.None,new Import(),null,null,"UiaLab",null);
        asm.Save("InteropLab.dll");
    }
}

// A complete external module. From the project folder, with SimpleTools.exe built:
//   mkdir modules\Hello
//   %WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:library /out:modules\Hello\Hello.dll /r:SimpleTools.exe examples\HelloModule.cs
// Then restart Simple Tools.
using SimpleTools;

public class HelloModule : ToolModule
{
    readonly TextSetting name;

    public override string Id { get { return "hello"; } }
    public override string Name { get { return "Hello"; } }
    public override string Description { get { return "Example module that shows a greeting."; } }

    public HelloModule()
    {
        name = AddSetting(new TextSetting("name", "Name", "Who to greet.", "world"));
        AddAction("greet", "Say hello", "", delegate { Host.Notify("Hello", "Hello, " + name.Value + "!"); });
    }
}

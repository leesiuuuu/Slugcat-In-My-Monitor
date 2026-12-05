// The browser starts the runtime with dotnet.create() and calls the [JSExport]
// methods in SlugcatWeb directly; Main only exists because the WebAssembly SDK
// builds an executable.
internal static class Program
{
    private static void Main() { }
}

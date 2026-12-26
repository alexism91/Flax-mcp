using Flax.Build;
using Flax.Build.NativeCpp;

public class FlaxMCP : GameModule
{
    /// <inheritdoc />
    public override void Setup(BuildOptions options)
    {
        base.Setup(options);

        BuildNativeCode = false;
        options.ScriptingAPI.IgnoreMissingDocumentationWarnings = true;
    }
}
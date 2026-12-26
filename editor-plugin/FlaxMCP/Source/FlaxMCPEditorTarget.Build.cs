using Flax.Build;

public class FlaxMCPEditorTarget : GameProjectEditorTarget
{
    /// <inheritdoc />
    public override void Init()
    {
        base.Init();

        Modules.Add("FlaxMCP");
        Modules.Add("FlaxMCPEditor");
    }
}
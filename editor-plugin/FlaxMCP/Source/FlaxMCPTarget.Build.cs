using Flax.Build;

public class FlaxMCPTarget : GameProjectTarget
{
    /// <inheritdoc />
    public override void Init()
    {
        base.Init();

        Modules.Add("FlaxMCP");
    }
}
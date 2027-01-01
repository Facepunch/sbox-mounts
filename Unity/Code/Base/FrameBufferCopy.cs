namespace Unity;

/// <summary>
/// Keeps its renderers asking for a copy of the frame behind them, for refraction. The engine only takes that from a
/// material for map geometry, and a scene's objects are made afresh whenever it opens.
/// </summary>
[Title( "Frame Buffer Copy" ), Category( "Unity" )]
public sealed class FrameBufferCopy : Component, Component.ExecuteInEditor
{
	/// <summary>The material attribute that asks for the copy, as the engine names it.</summary>
	public const string Attribute = "bWantsFBCopyTexture";

	protected override void OnUpdate()
	{
		foreach ( var renderer in Components.GetAll<ModelRenderer>() )
			if ( renderer.SceneObject is { } so && !so.Flags.WantsFrameBufferCopy ) so.Flags.WantsFrameBufferCopy = true;
	}
}

using Sandbox;
using Sandbox.Animation;

namespace SourceEngine2.Base;

// Prop creates its renderer when enabled, after the scene has been deserialized.
[Hide]
sealed class PropAnimation : Component
{
	[Property] public Graph Initial { get; set; }

	protected override void OnStart()
	{
		if ( GetComponent<SkinnedModelRenderer>() is { } renderer ) renderer.Animation.Graph = Initial;
	}
}

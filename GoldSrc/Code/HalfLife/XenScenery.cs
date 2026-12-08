using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class XenScenery : MapEntity
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public bool SynchronizedHair { get; set; }

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || !Renderer.IsValid() || !Renderer.SceneModel.IsValid() ) return;
		if ( Renderer.Model is not { AnimationCount: > 0 } ) return;
		Renderer.Sequence.TimeNormalized = SynchronizedHair ? 0 : new System.Random( GameObject.Id.GetHashCode() ).NextSingle();
	}
}

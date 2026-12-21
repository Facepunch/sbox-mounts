using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

internal sealed class SpikeMinePrefab( string game ) : EntityPrefab( game, SpikeMinePrefab.ModelFile, "Spike Mine" )
{
	internal const string ModelFile = "progs/spikmine.mdl";
	internal const string Item = "entities/spike_mine.prefab";

	protected override void Build( GameObject go, Model model, string path )
	{
		go.Tags.Add( "spike_mine" );
		var hull = go.AddComponent<BoxCollider>();
		hull.Center = model.Bounds.Center;
		hull.Scale = model.Bounds.Size;
		var mine = go.AddComponent<SpikeMine>();
		mine.Visual = new GameObject( go, true, "Model" ).AddComponent<SkinnedModelRenderer>();
		mine.Visual.Model = model;
		mine.Visual.Animation.Graph = Graph.Load( $"{path}/spike.frames.ag" );
		mine.SeekSound = Host.AssetPath( GameDirectory, "sound/hipitems/spikmine.wav", "vsnd" );
		mine.ExplosionSound = Host.AssetPath( GameDirectory, "sound/weapons/r_exp3.wav", "vsnd" );
		mine.ExplosionSprite = Host.AssetPath( GameDirectory, "progs/s_explod.spr", "sprite" );
	}
}

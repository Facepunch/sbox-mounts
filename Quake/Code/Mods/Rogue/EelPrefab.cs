using Sandbox.Animation;
using Sandbox.Npcs.Layers;

namespace Quake.Mods.Rogue;

internal sealed class EelPrefab( string game ) : MonsterPrefab( game, "progs/eel2.mdl", "Electric Eel", 100, 60,
	height: 56, walkSequence: "eelswim", flight: FlyingLayer.FlyingBounds.WaterOnly )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		string Sound( string name ) => Host.AssetPath( game, $"sound/eel/{name}.wav", "vsnd" );
		var eel = go.AddComponent<Eel>();
		eel.DisplayName = "Electric Eel";
		eel.Renderer = renderer;
		eel.Health = eel.MaxHealth = 60;
		eel.EyeHeight = 24;
		eel.Run = eel.Idle = renderer.Animation.Graph = Graph.Load( $"{path}/eelswim.loop.ag" );
		eel.Death = Graph.Load( $"{path}/eeldth.frames.ag" );
		eel.DeathSound = Sound( "edie3r" );
		eel.PainSound = Sound( "epain3" );
		eel.ChargeSound = Sound( "eatt1" );
		eel.Gibs = new[] { "eelgib", "gib1", "gib1", "gib1" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		eel.Weapon = AddAttack<EelDischarge>( go, "Discharge", range: 80, delay: 1.2f );
	}
}

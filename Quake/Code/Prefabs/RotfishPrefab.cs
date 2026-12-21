using Sandbox.Animation;
using Sandbox.Npcs.Layers;

namespace Quake;

internal sealed class RotfishPrefab( string game ) : MonsterPrefab( game, "progs/fish.mdl", "Rotfish", 120, 80, height: 48, walkSequence: "swim", flight: FlyingLayer.FlyingBounds.WaterOnly )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string sequence ) => Graph.Load( $"{path}/{sequence}.ag" );
		string Sound( string sound ) => Host.AssetPath( game, $"sound/fish/{sound}.wav", "vsnd" );
		var fish = go.AddComponent<Rotfish>();
		fish.EyeHeight = 24;
		ConfigureMonster( fish, renderer, 25, Clip( "swim.loop" ), Clip( "swim.frames" ) );
		fish.Bite = Clip( "attack" );
		fish.Pain = Clip( "pain" );
		fish.Death = Clip( "death" );
		fish.DeathSound = Sound( "death" );
		fish.BiteSound = Sound( "bite" );
		fish.IdleSound = Sound( "idle" );
		fish.Weapon = AddAttack<FishTeeth>( go, "Teeth", range: 60, delay: 1.8f );
	}
}

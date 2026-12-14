using Sandbox.Animation;
using Sandbox.Npcs.Layers;

namespace Quake;

internal sealed class ScragPrefab( string game ) : MonsterPrefab( game, "progs/wizard.mdl", "Scrag", 160, 80, walkSequence: "hover", flight: FlyingLayer.FlyingBounds.Anywhere )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var npc = go.AddComponent<Scrag>();
		ConfigureMonster( npc, renderer, 80, Clip( "hover.loop" ), Clip( "fly.loop" ) );
		npc.Attack = Clip( "magatt.frames" );
		npc.Pain = Clip( "pain" );
		npc.Death = Clip( "death" );
		npc.Gibs = new[] { "h_wizard", "gib2", "gib2", "gib2" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		npc.GibSound = Sound( "player/udeath" );
		npc.DeathSound = Sound( "wizard/wdeath" );
		npc.PainSound = Sound( "wizard/wpain" );
		npc.AttackSound = Sound( "wizard/wattack" );
		npc.HitSound = Sound( "wizard/hit" );
		if ( Host.AssetPath( game, "progs/w_spike.mdl", "vmdl" ) is { } spike ) npc.Spike = Model.Load( spike );
		npc.Weapon = AddAttack<ScragSpikes>( go, "Spikes", range: 1000, delay: 2.9f );
	}
}

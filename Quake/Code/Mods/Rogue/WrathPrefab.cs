using Sandbox.Animation;
using Sandbox.Npcs.Layers;

namespace Quake.Mods.Rogue;

internal sealed class WrathPrefab( string game, bool overlord = false ) : MonsterPrefab( game, overlord ? "progs/s_wrath.mdl" : "progs/wrath.mdl", overlord ? "Overlord" : "Wrath", 120, 80, height: overlord ? 56 : 64, walkSequence: overlord ? "s_wtwk" : "wrthwk", flight: FlyingLayer.FlyingBounds.Anywhere )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Wrath npc = overlord ? go.AddComponent<Overlord>() : go.AddComponent<Wrath>();
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string prefix = overlord ? "s_wt" : "wrth";
		ConfigureMonster( npc, renderer, overlord ? 1000 : 400, Clip( overlord ? "s_wrtfrm.loop" : "wrthfrme.loop" ), Clip( prefix + "wk.loop" ) );
		npc.Casts = [Clip( prefix + "aa" ), Clip( prefix + "ab" ), Clip( prefix + "ac" )];
		npc.Pains = [Clip( prefix + "pa" ), Clip( prefix + "pb" )];
		npc.Death = Clip( prefix + "dt.frames" );
		string[] gibs = overlord ? ["s_wrtgb2", "s_wrtgb3", "wrthgib1", "wrthgib2", "wrthgib3"] : ["wrthgib1", "wrthgib2", "wrthgib3"];
		npc.Gibs = gibs.Select( n => Host.AssetPath( game, $"progs/{n}.mdl", "vmdl" ) ).ToArray();
		if ( npc is Overlord boss )
		{
			boss.FleshGibs = new[] { "gib1", "gib2", "gib3" }.Select( n => Host.AssetPath( game, $"progs/{n}.mdl", "vmdl" ) ).ToArray();
			boss.Missile = Clip( "s_wtba" );
			boss.SmashSound = Sound( "s_wrath/smash" );
		}
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		npc.CastSound = Sound( "wrath/watt" );
		npc.PainSound = Sound( "wrath/wpain" );
		npc.DeathSound = Sound( "wrath/wdthc" );
		npc.ImpactSound = Sound( "weapons/r_exp3" );
		if ( Host.GetPalette( game ) is { Length: >= 12 } colors )
			npc.BurstColors = Enumerable.Range( 0, 4 ).Select( i => new Color32( colors[i * 3], colors[i * 3 + 1], colors[i * 3 + 2] ) ).ToArray();
		npc.Explosion = Host.AssetPath( game, "progs/s_explod.spr", "sprite" );
		if ( Host.AssetPath( game, "progs/w_ball.mdl", "vmdl" ) is { } ball ) npc.Ball = Model.Load( ball );
		npc.Weapon = AddAttack<WrathCast>( go, "Energy ball", range: 1000, delay: 0.1f );
	}
}

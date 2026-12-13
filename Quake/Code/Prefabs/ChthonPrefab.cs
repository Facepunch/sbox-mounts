using Sandbox.Animation;

namespace Quake;

internal sealed class ChthonPrefab( string game ) : EntityPrefab( game, "progs/boss.mdl", "Chthon" )
{
	protected override void Build( GameObject go, Model model, string path )
	{
		go.Tags.Add( "npc" );
		var hull = go.AddComponent<BoxCollider>();
		hull.Static = true;
		hull.Center = Vector3.Up * 140;
		hull.Scale = new Vector3( 256, 256, 280 );
		hull.Enabled = false;
		var body = new GameObject( go, true, "Body" ) { LocalPosition = Vector3.Up * 24 };
		var npc = go.AddComponent<Chthon>();
		npc.LavaColors = Splash.LavaColors( Host.GetPalette( GameDirectory ) );
		npc.Renderer = body.AddComponent<SkinnedModelRenderer>();
		npc.Renderer.Model = model;
		npc.Renderer.UseAnimGraph = true;
		npc.Clips = new[] { "rise", "attack.frames", "shocka", "shockb.frames", "shockc", "death" }.Select( n => Graph.Load( $"{path}/{n}.ag" ) ).ToArray();
		npc.Renderer.Animation.Graph = npc.Clips[0];
		npc.Renderer.Enabled = false;
		string Sound( string name ) => Host.AssetPath( GameDirectory, $"sound/{name}.wav", "vsnd" );
		npc.RiseSound = Sound( "boss1/out1" );
		npc.SightSound = Sound( "boss1/sight1" );
		npc.ThrowSound = Sound( "boss1/throw" );
		npc.PainSound = Sound( "boss1/pain" );
		npc.DeathSound = Sound( "boss1/death" );
		npc.ImpactSound = Sound( "weapons/r_exp3" );
		npc.ExplosionSprite = Host.AssetPath( GameDirectory, "progs/s_explod.spr", "sprite" );
		if ( Host.AssetPath( GameDirectory, "progs/lavaball.mdl", "vmdl" ) is { } lava ) npc.LavaBall = Model.Load( lava );
	}
}

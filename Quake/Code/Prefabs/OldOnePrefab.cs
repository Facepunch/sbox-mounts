using Sandbox.Animation;

namespace Quake;

internal sealed class OldOnePrefab( string game ) : EntityPrefab( game, "progs/oldone.mdl", "Shub-Niggurath" )
{
	protected override void Build( GameObject go, Model model, string path )
	{
		go.Tags.Add( "npc" );
		var hull = go.AddComponent<BoxCollider>();
		hull.Static = true;
		hull.Scale = new Vector3( 320, 256, 280 );
		hull.Center = Vector3.Up * 140;
		var body = new GameObject( go, true, "Body" ) { LocalPosition = Vector3.Up * 24 };
		var renderer = body.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = true;
		renderer.Animation.Graph = Graph.Load( $"{path}/old.loop.ag" );
		var boss = go.AddComponent<OldOne>();
		boss.Renderer = renderer;
		boss.Thrash = Graph.Load( $"{path}/shake.frames.ag" );
		boss.TeleportSound = Host.AssetPath( GameDirectory, "sound/misc/r_tele1.wav", "vsnd" );
		boss.DeathSound = Host.AssetPath( GameDirectory, "sound/boss2/death.wav", "vsnd" );
		boss.Gibs = new[] { "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( GameDirectory, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		if ( Host.AssetPath( GameDirectory, "progs/player.mdl", "vmdl" ) is { } playerPath && Model.Load( playerPath ) is { IsError: false } modelPlayer )
		{
			var ranger = new GameObject( go, true, "Ranger" );
			ranger.LocalPosition = new Vector3( -32, -264, 24 );
			ranger.LocalRotation = Rotation.FromYaw( 290 );
			boss.Ranger = ranger.AddComponent<SkinnedModelRenderer>();
			boss.Ranger.Model = modelPlayer;
			boss.Ranger.UseAnimGraph = true;
			boss.Ranger.Animation.Graph = Graph.Load( $"{playerPath}/axrun.frames.ag" );
			boss.Ranger.Enabled = false;
		}
		boss.PopSound = Host.AssetPath( GameDirectory, "sound/boss2/pop2.wav", "vsnd" );
	}
}

namespace Quake.Mods.Mg3;

[Hide]
public sealed class Ring : Component
{
	[Property] public GameObject Pickup { get; set; }
	[Property] public string RevealSound { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( Show ) )] private bool Revealed { get; set; }

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		var start = WorldPosition + Vector3.Up * 6;
		var hull = new BBox( new Vector3( -16, -16, -24 ), new Vector3( 16, 16, 32 ) );
		var ground = Scene.Trace.Box( hull, start, start + Vector3.Down * 256 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) WorldPosition = ground.EndPosition;
	}

	public void Reveal()
	{
		if ( !Networking.IsHost || !Pickup.IsValid() ) return;
		Revealed = true;
		MapAudio.Play( RevealSound, WorldPosition );
	}

	private void Show( bool previous, bool current )
	{
		if ( current && Pickup.IsValid() ) Pickup.Enabled = true;
	}
}

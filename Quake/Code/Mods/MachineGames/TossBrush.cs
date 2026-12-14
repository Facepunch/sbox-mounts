namespace Quake.Mods.MachineGames;

[Hide]
public sealed class TossBrush : Component
{
	[Property] public Vector3 Velocity { get; set; }
	[Property] public Vector3 Variation { get; set; }
	[Property] public Vector3 Hull { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public string SoundPath { get; set; }
	[Property] public bool Bounce { get; set; }
	[Property] public bool RemoveAtRest { get; set; }
	[Property] public float MinimumTravel { get; set; }
	[Sync( SyncFlags.FromHost ), Change( nameof( SetHull ) )] private bool Falling { get; set; }
	private bool used;
	private BoxCollider box;
	private Vector3 start;
	private Vector3 velocity;

	private void SetHull( bool previous, bool falling )
	{
		if ( GetComponent<ModelCollider>( true ) is { } model ) model.Enabled = !falling;
		if ( !falling )
		{
			if ( box.IsValid() ) box.Destroy();
			return;
		}
		box = GameObject.AddComponent<BoxCollider>();
		box.Scale = Hull;
	}

	public async void Activate()
	{
		if ( !Networking.IsHost || used ) return;
		used = true;
		if ( Delay > 0 ) await GameTask.DelaySeconds( Delay );
		if ( !IsValid ) return;
		start = WorldPosition;
		velocity = Velocity + Variation * new Vector3( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ) );
		Falling = true;
		if ( SoundPath is not null ) MapAudio.Play( SoundPath, start );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !Falling ) return;

		velocity += Vector3.Down * (800 * Time.Delta);
		var hit = Scene.Trace.Box( new BBox( -Hull * 0.5f, Hull * 0.5f ), WorldPosition, WorldPosition + velocity * Time.Delta )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		if ( !hit.StartedSolid ) WorldPosition = hit.EndPosition;
		if ( !hit.Hit && !hit.StartedSolid ) return;

		float intoSurface = Vector3.Dot( velocity, hit.Normal );
		if ( intoSurface < 0 ) velocity -= hit.Normal * (intoSurface * (Bounce ? 1.5f : 1f));
		if ( !hit.StartedSolid && (hit.Normal.z <= 0.7f || (Bounce && velocity.z >= 60)) ) return;

		Falling = false;
		if ( RemoveAtRest && (MinimumTravel == 0 || WorldPosition.Distance( start ) > MinimumTravel) )
			GameObject.Destroy();
	}
}

namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class EarthquakeTrigger : Component
{
	[Property] public Earthquake Controller { get; set; }
	[Property] public float Duration { get; set; }

	public void Activate()
	{
		if ( Networking.IsHost && Controller.IsValid() ) Controller.Extend( Duration );
	}
}

[Hide]
public sealed class Earthquake : Component
{
	[Property] public string Rumble { get; set; }
	[Property] public string EndSound { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Shaking { get; set; }
	private TimeUntil finish;
	private bool audible;
	private SoundHandle playback;

	internal void Extend( float duration )
	{
		if ( duration <= 0 || (Shaking && finish >= duration) ) return;
		finish = duration;
		Shaking = true;
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && Shaking && finish <= 0 ) Shaking = false;
		if ( audible != Shaking )
		{
			audible = Shaking;
			playback?.Stop();
			playback = MapAudio.PlayNonSpatial( Shaking ? Rumble : EndSound );
		}
		if ( !Shaking ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy || !player.IsOnGround || !player.Body.IsValid() ) continue;
			player.PreventGrounding( Time.Delta );
			player.Body.Velocity += Vector3.Up * Game.Random.Float( 0, 150 );
		}
	}

	protected override void OnDisabled()
	{
		playback?.Stop();
		audible = false;
	}
}

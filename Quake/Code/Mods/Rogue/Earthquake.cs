namespace Quake.Mods.Rogue;

[Hide]
public sealed class Earthquake : Component
{
	[Property] public Collider Field { get; set; }
	[Property] public float Intensity { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public bool RandomTiming { get; set; }
	[Property] public string Sound { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Shaking { get; set; }
	private TimeUntil change, rumble;
	private readonly HashSet<PlayerController> shaken = [];

	protected override void OnStart()
	{
		if ( Networking.IsHost && !Field.IsValid() ) change = 1 + Period( Interval, 60 );
	}

	private float Period( float seconds, float fallback ) =>
		(seconds == 0 ? fallback : seconds) * (RandomTiming ? Game.Random.Float( 0, 1 ) : 1);

	public void Toggle()
	{
		if ( Networking.IsHost ) Shaking = !Shaking;
	}

	protected override void OnFixedUpdate()
	{
		bool local = Field.IsValid();
		if ( !local && Networking.IsHost && change <= 0 )
		{
			Shaking = !Shaking;
			change = Shaking ? Period( Duration, 20 ) : Period( Interval, 60 );
		}
		if ( !Shaking ) return;
		if ( local )
		{
			shaken.Clear();
			foreach ( var other in Field.Touching )
			{
				if ( !other.IsValid() ) continue;
				if ( Networking.IsHost && rumble <= 0 )
				{
					MapAudio.Play( Sound, WorldPosition );
					rumble = 1;
				}
				if ( other.GetComponentInParent<PlayerController>() is { } player && shaken.Add( player ) ) Shake( player );
			}
			return;
		}
		if ( !Application.IsHeadless && rumble <= 0 )
		{
			MapAudio.PlayLocal( Sound, WorldPosition, 1, attenuation: 0 );
			rumble = 1;
		}
		foreach ( var player in Scene.GetAllComponents<PlayerController>() ) Shake( player );
	}

	private void Shake( PlayerController player )
	{
		if ( player.IsProxy || !player.IsOnGround || !player.Body.IsValid() ) return;
		player.Body.Velocity += new Vector3( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ) ) * Intensity;
	}
}

[Hide]
public sealed class EarthquakeStop : Component, Component.ITriggerListener
{
	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !other.IsValid() || !other.GetComponentInParent<PlayerController>().IsValid() ) return;
		Scene.GetAllComponents<Earthquake>().FirstOrDefault( quake => !quake.Field.IsValid() )?.GameObject.Destroy();
	}
}

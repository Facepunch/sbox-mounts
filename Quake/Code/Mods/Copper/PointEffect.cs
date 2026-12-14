namespace Quake.Mods.Copper;

[Hide]
public sealed class PointEffect : Component
{
	[Property] public Component Map { get; set; }
	[Property] public int Count { get; set; }
	[Property] public bool Cooperative { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Variation { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public string SpritePath { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public string[] TeleportSounds { get; set; }
	[Property] public Color32[] Colors { get; set; }

	public void Activate()
	{
		if ( !Networking.IsHost ) return;
		if ( Count == -4 ) Count = PlayerCount.ForMode( Cooperative );
		if ( Count <= 0 ) return;
		_ = Play( WorldPosition, Count );
	}

	// Copper schedules each use independently. Its pending events survive removal of the trigger.
	private async Task Play( Vector3 origin, int count )
	{
		var map = Map;
		float wait = count == 1 && Delay == 0 ? 0 : Delay + Game.Random.Float() * Variation;
		for ( int i = 0; i < count; i++ )
		{
			if ( wait > 0 ) await GameTask.DelaySeconds( wait );
			if ( !map.IsValid() ) return;
			if ( TeleportSounds is not null )
			{
				Teleport( origin, Colors, TeleportSounds.Length > 0 ? Game.Random.FromArray( TeleportSounds ) : null );
			}
			else
			{
				var source = this.IsValid() ? this : map;
				if ( Damage > 0 ) Blast.Damage( source, source.GameObject, origin, Damage );
				if ( SpritePath is not null ) Blast.Show( SpritePath, origin );
				Blast.PlayEffects( origin, Sound, 1, 1, true );
			}
			wait = Interval + Game.Random.Float() * Variation;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Teleport( Vector3 origin, Color32[] colors, string sound )
	{
		if ( Application.IsHeadless ) return;
		if ( colors is { Length: > 0 } ) Splash.Teleport( origin, colors );
		MapAudio.PlayLocal( sound, origin, 1 );
	}
}

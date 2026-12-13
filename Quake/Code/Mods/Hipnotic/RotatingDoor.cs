using System;

namespace Quake.Mods.Hipnotic;

[Hide]
public sealed class RotatingDoor : RotatingBrush
{
	[Property] public Angles OpenAngles { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public bool StayOpen { get; set; }
	[Property] public SoundEvent MoveSound { get; set; }
	[Property] public SoundEvent StopSound { get; set; }

	private float fraction;
	private int direction;
	private SoundHandle playback;

	public void Activate()
	{
		if ( Networking.IsHost && direction == 0 )
			Travel( fraction == 0 ? 1 : -1 );
	}

	private void Travel( int step )
	{
		direction = step;
		Play( true );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || direction == 0 ) return;
		fraction = Math.Clamp( fraction + direction * Time.Delta / Duration, 0, 1 );
		Turn( OpenAngles * fraction );
		if ( fraction is > 0 and < 1 ) return;

		if ( fraction == 0 && StayOpen )
		{
			Travel( 1 );
			return;
		}
		direction = 0;
		Play( false );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void Play( bool moving )
	{
		playback?.Stop();
		var sound = moving ? MoveSound : StopSound;
		if ( !Application.IsHeadless && sound.IsValid() ) playback = Sound.Play( sound, WorldPosition );
	}

	protected override void OnDisabled() => playback?.Stop();
}

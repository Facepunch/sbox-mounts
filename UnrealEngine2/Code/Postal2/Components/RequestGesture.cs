using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public class RequestGesture : Weapon
{
	[Property] public SpeechLine[] Lines { get; set; }
	[Property] public float GestureDuration { get; set; }
	[Property] public float SpeedVariation { get; set; }

	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		int line = Game.Random.Int( 0, Lines.Length - 1 );
		float speed = 1 + Game.Random.Float( SpeedVariation );
		SetNextFire( PrimaryDelay > 0 ? PrimaryDelay : MathF.Max( 2 * FireTweenDuration + GestureDuration / speed, Lines[line].Duration + 1 ) );
		Ask( line, speed );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Ask( int line, float speed )
	{
		if ( Application.IsDedicatedServer || (uint)line >= (uint)Lines.Length ) return;
		PlayRequest( line, speed );
	}

	protected void PlayRequest( int line, float speed )
	{
		if ( WeaponModel?.Renderer is { } renderer )
		{
			if ( SpeedVariation > 0 ) renderer.Animation.Parameters.TrySet( "gesture_speed", speed.Clamp( 1, 1 + SpeedVariation ) );
			renderer.Animation.Parameters.TryTrigger( "b_attack" );
		}
		PlayAt( Lines[line].LoadSound(), AimRay.Position );
	}

	protected static void PlayAt( SoundFile file, Vector3 position )
	{
		if ( !Application.IsDedicatedServer && file.IsValid() && Sound.PlayFile( file ) is { } handle && handle.IsValid() )
			handle.Position = position;
	}
}

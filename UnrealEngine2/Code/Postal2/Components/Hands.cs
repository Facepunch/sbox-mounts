using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public partial class Hands : Weapon
{
	public record struct Gesture( string Clip, float Duration, float SpeedVariation );
	[Property] public Gesture SingleGesture { get; set; }
	[Property] public Gesture DoubleGesture { get; set; }
	[Property] public Gesture MultiplayerPrimary { get; set; }
	[Property] public Gesture MultiplayerSecondary { get; set; }

	[Property] public SpeechLine Insult { get; set; }

	public override bool CanSecondaryAttack() => Networking.IsActive && base.CanSecondaryAttack();
	public override void PrimaryAttack()
	{
		Play( Networking.IsActive ? MultiplayerPrimary : Game.Random.Float() <= 0.05f ? DoubleGesture : SingleGesture );
		if ( Networking.IsActive ) PlaySignal( false );
		else
		{
			PlayHolderSound( Insult.LoadSound() );
			Npcs.MountedPawn.HearInsult( Attacker, AimRay, Insult.Duration );
		}
	}
	public override void SecondaryAttack()
	{
		Play( MultiplayerSecondary );
		PlaySignal( true );
	}

	void Play( Gesture gesture )
	{
		float speed = 1 + Game.Random.Float( 0, gesture.SpeedVariation );
		var delay = FireTweenDuration + gesture.Duration / speed;
		SetNextFire( Networking.IsActive ? delay : System.MathF.Max( delay, Insult.Duration + 0.5f ) );
		if ( WeaponModel?.Renderer is { } renderer )
		{
			if ( gesture.SpeedVariation > 0 ) renderer.Animation.Parameters.TrySet( "gesture_speed", speed );
			renderer.Animation.Parameters.TryTrigger( gesture.Clip );
		}
	}
}

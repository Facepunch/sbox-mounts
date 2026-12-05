using Sandbox;
using Sandbox.Animation;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record HandGestureSetup( string Model, float PrimarySpeed, float SecondarySpeed, float Variation, float DrawSpeed, bool HasCommandGestures ) : WeaponSetup
{
	internal sealed record CarrySettings( float Reach, float Distance, float ThrowVelocity, float ActorMass, float Duration,
		float RagdollDistance, float RagdollSpring, float RagdollForce, float RagdollDuration, Color Color, string Sound );
	public CarrySettings Carry { get; init; }
	public string[] Clips { get; } = HasCommandGestures ? ["pl_fuckyou", "pl_fuckyoutwice", "Point", "Stay"] : ["pl_fuckyou", "pl_fuckyoutwice"];
	public float Speed( string clip ) => clip is "Stay" or "pl_fuckyoutwice" ? SecondarySpeed : PrimarySpeed;

	public override Hands Create( GameObject root, string mount )
	{
		Clip Load( string name ) => Clip.Load( $"mount://{mount}/{Model}/{name}.anim" );
		Hands hands;
		if ( Carry is { } settings )
		{
			var enhanced = root.AddComponent<EnhancedHands>();
			enhanced.Reach = settings.Reach * Units.InchesPerUnit;
			enhanced.HoldDistance = settings.Distance * Units.InchesPerUnit;
			// Karma applies one hundredth of the scripted impulse in actor-space velocity units.
			enhanced.ThrowStrength = settings.ThrowVelocity * (Units.InchesPerUnit / Units.GameplayMassPerKarmaMass);
			enhanced.ThrowForce = enhanced.ThrowStrength * settings.ActorMass;
			enhanced.ThrowDuration = settings.Duration;
			enhanced.RagdollDistance = settings.RagdollDistance * Units.InchesPerUnit;
			enhanced.RagdollSpring = settings.RagdollSpring;
			enhanced.RagdollThrowForce = settings.RagdollForce * Units.InchesPerUnit;
			enhanced.RagdollThrowDuration = settings.RagdollDuration;
			enhanced.ChargeColor = settings.Color;
			enhanced.ThrowSound = GameResource.Load<SoundEvent>( $"mount://{mount}/{settings.Sound}" );
			hands = enhanced;
		}
		else hands = root.AddComponent<Hands>();
		var donor = $"mount://{mount}/models/Characters/Avg_Dude.vmdl";
		hands.FollowSignalPath = $"{donor}/s_followme.anim";
		hands.StaySignalPath = $"{donor}/MP_Characters/anim_MP/s_stayhere.anim";
		hands.Insult = LoadSpeech( mount, "DudeDialog/dude_fuckyou" );
		hands.UsesAmmo = false;
		hands.PrimaryAutomatic = hands.SecondaryAutomatic = false;
		hands.DeployTime = Load( "Load" ).Duration / DrawSpeed;
		Hands.Gesture Gesture( string name ) => new( name, Load( name ).Duration / Speed( name ), Variation / Speed( name ) );
		hands.SingleGesture = Gesture( "pl_fuckyou" );
		hands.DoubleGesture = Gesture( "pl_fuckyoutwice" );
		hands.MultiplayerPrimary = HasCommandGestures ? Gesture( "Point" ) : hands.SingleGesture;
		hands.MultiplayerSecondary = HasCommandGestures ? Gesture( "Stay" ) : hands.DoubleGesture;
		return hands;
	}
}

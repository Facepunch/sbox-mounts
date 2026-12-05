using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public abstract partial class BystanderRequest
{
	[Property] public GameObject HandPrefab { get; set; }
	[Property] public Vector3 HandOffset { get; set; }
	[Property] public Hands.Gesture Finger { get; set; }
	[Property] public SpeechLine Insult { get; set; }

	GameObject hand;
	TimeUntil handTime;
	protected TimeUntil next;
	protected abstract bool InConversation { get; }

	public override bool CanSecondaryAttack() => NextSecondaryFire <= 0 && IsActive && !InConversation && next <= 0;

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( hand.IsValid() && handTime <= 0 ) hand.Destroy();
	}

	public override void SecondaryAttack()
	{
		SetNextFire( FireTweenDuration + Finger.Duration / (1 + Finger.SpeedVariation) );
		FlipOff();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void FlipOff()
	{
		if ( !IsActive || !IsHeld || InConversation || next > 0 ) return;
		float speed = 1 + Game.Random.Float( Finger.SpeedVariation );
		next = MathF.Max( FireTweenDuration + Finger.Duration / speed, Insult.Duration + 0.5f );
		ShowFinger( speed );
		Npcs.MountedPawn.HearInsult( Attacker, AimRay, Insult.Duration );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowFinger( float speed )
	{
		PlayAt( Insult.LoadSound(), AimRay.Position );
		if ( IsProxy || !ViewModel.IsValid() ) return;
		hand?.Destroy();
		hand = HandPrefab.Clone( new CloneConfig { Parent = ViewModel, StartEnabled = false } );
		hand.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		hand.Tags.Add( "firstperson", "viewmodel" );
		hand.LocalTransform = new Transform( HandOffset - ViewOffset, Rotation.Identity, new Vector3( 1, -1, 1 ) );
		hand.Enabled = true;
		var parameters = hand.GetComponent<BaseWeaponModel>().Renderer.Animation.Parameters;
		if ( Finger.SpeedVariation > 0 ) parameters.TrySet( "gesture_speed", speed );
		parameters.TryTrigger( Finger.Clip );
		handTime = FireTweenDuration + Finger.Duration / speed;
	}
}

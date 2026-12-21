using Sandbox;
using Sandbox.Npcs;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class DonationCan : BystanderRequest
{
	[Property] public float LowerDuration { get; set; }
	[Property] public Vector2 Amount { get; set; }
	[Property] public SoundEvent SingleCoin { get; set; }
	[Property] public SoundEvent MultipleCoins { get; set; }
	[Property] public SpeechLine[] Thanks { get; set; }
	[Sync( SyncFlags.FromHost )] public int Collected { get; private set; }

	enum Stage { Idle, Asked, Replying, Refused, Receiving, Depositing, Received }
	Stage stage;
	BaseNpc listener;
	PetitionListener respondent;
	int donations;
	bool waiting;
	protected override bool InConversation => waiting;

	public override bool CanPrimaryAttack() => !waiting && base.CanPrimaryAttack();
	public override void PrimaryAttack() => Request( AimRay.Forward );

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Request( Vector3 forward )
	{
		if ( !IsActive || !IsHeld || stage != Stage.Idle || next > 0 || !(forward.LengthSquared is > 0.99f and < 1.01f) ) return;
		listener = FindListener( forward );
		int attempts = 0;
		if ( listener.IsValid() )
		{
			respondent = listener.GameObject.Components.GetOrCreate<PetitionListener>();
			if ( !respondent.TryBegin( this ) ) return;
			attempts = respondent.Requests;
			stage = Stage.Asked;
		}
		int line = Math.Clamp( attempts, 0, 2 ) * 4 + Game.Random.Int( 0, 3 );
		float speed = 1 + Game.Random.Float( SpeedVariation );
		float lowerSpeed = 1 + Game.Random.Float( SpeedVariation );
		QuestionDuration = Lines[line].Duration;
		var gestureTime = MathF.Max( QuestionDuration + 1, 2 * FireTweenDuration + (GestureDuration - LowerDuration) / speed + LowerDuration / lowerSpeed );
		next = stage == Stage.Asked ? QuestionDuration + 0.3f : gestureTime;
		Show( line, speed, lowerSpeed, gestureTime, stage == Stage.Asked );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Show( int line, float speed, float lowerSpeed, float delay, bool wait )
	{
		waiting = wait;
		SetNextFire( delay );
		if ( Application.IsDedicatedServer ) return;
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "lower_speed", lowerSpeed );
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "wait_for_reply", wait );
		PlayRequest( line, speed );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || stage == Stage.Idle || next > 0 ) return;
		if ( stage is not (Stage.Received or Stage.Refused) && !PaysAttention( listener, AimRay ) ) { Finish(); return; }
		if ( stage == Stage.Asked )
		{
			if ( !PrepareReply( respondent, listener ) ) { Finish(); return; }
			stage = Stage.Replying;
		}
		else if ( stage == Stage.Replying )
		{
			float duration = PlayReply( listener );
			stage = Reply == PetitionAnswer.Agree ? Stage.Receiving : Stage.Refused;
			next = Reply == PetitionAnswer.Agree ? duration * 0.5f : duration;
		}
		else if ( stage == Stage.Receiving )
		{
			respondent.CompleteExchange();
			stage = Stage.Depositing;
			next = 1;
		}
		else if ( stage == Stage.Depositing )
		{
			int amount = (int)Game.Random.Float( Amount.x, Amount.y );
			Collected += amount;
			donations++;
			Deposit( amount );
			stage = Stage.Received;
			next = 1;
		}
		else
		{
			if ( stage == Stage.Refused ) next = ReactToRefusal( listener, respondent );
			Finish();
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Deposit( int amount )
	{
		if ( !Application.IsDedicatedServer ) Sound.Play( amount >= 100 ? MultipleCoins : SingleCoin, Holder?.GameObject.WorldPosition ?? WorldPosition );
	}

	void Finish()
	{
		int reply = stage == Stage.Received && donations <= Thanks.Length ? donations - 1 : -1;
		Lower( reply );
		if ( reply >= 0 ) next = Thanks[reply].Duration;
		ReleaseListener();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Lower( int reply )
	{
		waiting = false;
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "wait_for_reply", false );
		if ( reply >= 0 )
		{
			SetNextFire( Thanks[reply].Duration );
			PlayAt( Thanks[reply].LoadSound(), AimRay.Position );
		}
	}

	void ReleaseListener()
	{
		if ( respondent.IsValid() && respondent.Speaker == this ) respondent.Speaker = null;
		respondent = null;
		listener = null;
		stage = Stage.Idle;
	}

	protected override void OnHolstered()
	{
		waiting = false;
		ReleaseListener();
		base.OnHolstered();
	}
}

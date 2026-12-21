using Sandbox;
using Sandbox.Npcs;
using Sandbox.Rendering;
using Sandbox.UI;
using System;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class PetitionClipboard : BystanderRequest
{
	[Property] public GameObject HandsWeapon { get; set; }
	[Property] public float SignTime { get; set; }
	[Property] public float WriteTime { get; set; }
	[Property] public int Capacity { get; set; }
	[Property] public SoundEvent Writing { get; set; }
	[Property] public SpeechLine Thanks { get; set; }
	[Sync( SyncFlags.FromHost )] public int Signatures { get; private set; }

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		float scale = painter.Bounds.Height / 900;
		using var scope = painter.Scope();
		painter.TextStyle = new TextStyle( "Roboto", 20 * scale, Color.White ) { Alignment = TextFlag.RightBottom };
		painter.Text( $"Signatures  {Signatures} / {Capacity}", painter.Bounds.Shrink( 32 * scale ) );
	}

	enum Stage { Idle, Asked, Replying, Refused, Accepted, Signing, Written, Complete }
	PetitionListener respondent;
	Stage stage;
	BaseNpc listener;
	protected override bool InConversation => stage != Stage.Idle;
	TimeUntil nextRequest;

	public override bool CanPrimaryAttack() => Signatures < Capacity && base.CanPrimaryAttack();
	public override void PrimaryAttack()
	{
		SetNextFire( FireTweenDuration + GestureDuration / (1 + SpeedVariation) );
		Request( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Request( Vector3 forward )
	{
		if ( !IsActive || !IsHeld || nextRequest > 0 || next > 0 || stage != Stage.Idle || Signatures >= Capacity || !(forward.LengthSquared is > 0.99f and < 1.01f) ) return;
		listener = FindListener( forward );

		int attempts = 0;
		if ( listener.IsValid() )
		{
			respondent = listener.GameObject.Components.GetOrCreate<PetitionListener>();
			if ( !respondent.TryBegin( this ) ) return;
			attempts = respondent.Requests;
		}
		int line = Math.Clamp( attempts, 0, 2 ) * 2 + Game.Random.Int( 0, 1 );
		float speed = 1 + Game.Random.Float( SpeedVariation );
		ShowRequest( line, speed );
		// Losing the listener ends the conversation while the speaker finishes the line.
		QuestionDuration = Lines[line].Duration;
		nextRequest = QuestionDuration + 1;
		next = listener.IsValid() ? QuestionDuration + 0.3f : MathF.Max( FireTweenDuration + GestureDuration / speed, QuestionDuration + 1 );
		if ( listener.IsValid() ) stage = Stage.Asked;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || stage == Stage.Idle ) return;
		if ( stage == Stage.Complete )
		{
			if ( next <= 0 ) PutAway();
			return;
		}
		if ( next > 0 ) return;
		if ( !IsActive || !IsHeld || (stage is not (Stage.Written or Stage.Refused) && !PaysAttention( listener, AimRay )) )
		{
			ResetConversation();
			return;
		}
		switch ( stage )
		{
			case Stage.Asked:
				if ( !PrepareReply( respondent, listener ) ) { ResetConversation(); return; }
				stage = Stage.Replying;
				break;
			case Stage.Replying:
				float duration = PlayReply( listener );
				stage = Reply == PetitionAnswer.Agree ? Stage.Accepted : Stage.Refused;
				next = duration * (Reply == PetitionAnswer.Agree ? 0.5f : 1);
				break;
			case Stage.Refused:
				ResetConversation( ReactToRefusal( listener, respondent ) );
				break;
			case Stage.Accepted:
				// The bystander commits at handoff. The clipboard still waits for the writing cue.
				if ( respondent.IsValid() ) respondent.CompleteExchange();
				Sign();
				stage = Stage.Signing;
				next = WriteTime;
				break;
			case Stage.Signing:
				PlayCue( false );
				stage = Stage.Written;
				next = SignTime - WriteTime;
				break;
			case Stage.Written:
				Signatures++;
				PlayCue( true );
				ResetConversation();
				if ( Signatures == Capacity ) stage = Stage.Complete;
				next = Thanks.Duration + 1;
				break;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowRequest( int line, float speed )
	{
		if ( !Application.IsDedicatedServer ) PlayRequest( line, speed );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Sign() => WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "sign" );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayCue( bool thanks )
	{
		if ( thanks ) PlayAt( Thanks.LoadSound(), AimRay.Position );
		else if ( !Application.IsDedicatedServer ) Sound.Play( Writing, Holder?.GameObject.WorldPosition ?? WorldPosition );
	}

	void ResetConversation( float delay = 0 )
	{
		if ( respondent.IsValid() && respondent.Speaker == this ) respondent.Speaker = null;
		respondent = null;
		stage = Stage.Idle;
		listener = null;
		next = delay;
	}

	void PutAway()
	{
		var inventory = Inventory;
		if ( !inventory.IsValid() ) return;
		inventory.Remove( this );
		var hands = inventory.Items.FirstOrDefault( item => item is Hands ) ?? inventory.Pickup( HandsWeapon );
		if ( hands.IsValid() ) inventory.Switch( hands );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		if ( Networking.IsHost && Signatures >= Capacity ) stage = Stage.Complete;
	}

	protected override void OnHolstered()
	{
		ResetConversation();
		base.OnHolstered();
	}
}

using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class LostDogPhoto : BystanderRequest
{
	[Property] public float AskTime { get; set; }
	[Property] public Vector2 EndDelay { get; set; }
	[Property] public string[] ReactionPaths { get; set; }

	readonly HashSet<Guid> asked = new();
	int responses;
	bool repeat;
	BaseNpc listener;
	PetitionListener respondent;
	TimeUntil check, listenUntil;
	bool waiting, lowering;
	protected override bool InConversation => waiting;

	public override bool CanPrimaryAttack() => !waiting && base.CanPrimaryAttack();

	public override void PrimaryAttack()
	{
		SetNextFire( PrimaryDelay );
		Request( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Request( Vector3 forward )
	{
		if ( !IsActive || !IsHeld || next > 0 || waiting || !(forward.LengthSquared is > 0.99f and < 1.01f) ) return;
		listener = FindListener( forward );
		if ( listener.IsValid() )
		{
			respondent = listener.GameObject.Components.GetOrCreate<PetitionListener>();
			if ( !respondent.TryBegin( this ) ) return;
		}
		waiting = listener.IsValid();
		repeat = waiting && !asked.Add( listener.Id );
		int line = Math.Min( responses, Lines.Length / 2 - 1 ) * 2 + Game.Random.Int( 0, 1 );
		next = PrimaryDelay;
		check = AskTime + 0.1f;
		listenUntil = Lines[line].Duration + 0.3f;
		Show( line, waiting );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Show( int line, bool wait )
	{
		waiting = wait;
		if ( Application.IsDedicatedServer ) return;
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "wait_for_reply", wait );
		PlayRequest( line, 1 );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || !waiting || check > 0 ) return;
		if ( lowering )
		{
			next = PrimaryDelay - AskTime;
			// The last two replies are reserved for asking the same bystander again.
			Lower( repeat ? Game.Random.Int( ReactionPaths.Length - 2, ReactionPaths.Length - 1 )
				: responses == 0 ? 6 : Math.Min( responses - 1, 6 ) );
			waiting = lowering = false;
			return;
		}
		bool listening = PaysAttention( listener, AimRay );
		if ( listenUntil > 0 && listening )
		{
			check = 0.1f;
			return;
		}

		check = Game.Random.Float( EndDelay.x, EndDelay.y );
		if ( listening )
		{
			bool recognized = true;
			if ( listener is Npcs.MountedPawn pawn )
				check += pawn.ShownChampPhoto( Attacker, out recognized );
			else
			{
				int reply = Game.Random.Int( 0, Replies.Length - 1 );
				PlayReply( reply, listener );
				check += Replies[reply].Duration;
			}
			if ( recognized && !respondent.HasSeenChampPhoto )
			{
				respondent.HasSeenChampPhoto = true;
				responses++;
			}
		}
		ReleaseListener();
		lowering = true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Lower( int reaction )
	{
		waiting = false;
		if ( !IsProxy ) SetNextFire( PrimaryDelay - AskTime );
		if ( Application.IsDedicatedServer ) return;
		WeaponModel?.Renderer?.Animation.Parameters.TrySet( "wait_for_reply", false );
		PlayAt( SoundFile.Load( ReactionPaths[reaction] ), AimRay.Position );
	}

	void ReleaseListener()
	{
		if ( respondent.IsValid() && respondent.Speaker == this ) respondent.Speaker = null;
		respondent = null;
		listener = null;
	}

	protected override void OnHolstered()
	{
		waiting = lowering = false;
		ReleaseListener();
		base.OnHolstered();
	}
}

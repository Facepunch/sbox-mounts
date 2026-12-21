using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public abstract partial class BystanderRequest : RequestGesture
{
	[Property] public Vector3 FireOffset { get; set; }
	[Property] public float Reach { get; set; }
	[Property] public float PlayerViewCone { get; set; }
	[Property] public float AskRadius { get; set; }

	[Property] public SpeechLine[] Replies { get; set; }
	[Property] public SpeechLine[] RefusalReactions { get; set; }

	private protected float QuestionDuration;
	private protected PetitionAnswer Reply;

	private protected bool PrepareReply( PetitionListener respondent, BaseNpc npc )
	{
		if ( respondent.Answer( npc, Attacker ) is not PetitionAnswer answer ) return false;
		Reply = answer;
		if ( npc is Npcs.MountedPawn pawn )
		{
			// Longer questions leave a pause before the reply. Agreeing adds the pawn's own reaction time.
			var pause = System.MathF.Max( 0, QuestionDuration - (2 - pawn.Reactivity + pawn.Rebel) );
			next = answer switch
			{
				PetitionAnswer.Agree => pause + System.MathF.Max( 0, 1 - pawn.Reactivity ),
				PetitionAnswer.Apologize or PetitionAnswer.Refuse => pause * Game.Random.Float(),
				_ => 0
			};
		}
		return true;
	}

	private protected float ReactToRefusal( BaseNpc npc, PetitionListener respondent )
	{
		if ( !npc.IsValid() || npc.Health <= 0 || !respondent.IsValid() || respondent.Requests <= 0 || Reply is not (PetitionAnswer.Apologize or PetitionAnswer.Refuse)
			|| RefusalReactions is not { Length: > 0 } ) return 0;

		int line = Game.Random.Int( 0, RefusalReactions.Length - 1 );
		PlayRefusalReaction( line );
		return RefusalReactions[line].Duration + 0.5f;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayRefusalReaction( int index )
	{
		var line = RefusalReactions[index];
		if ( !IsProxy ) SetNextFire( line.Duration + 0.5f );
		if ( !Application.IsDedicatedServer ) PlayAt( line.LoadSound(), AimRay.Position );
	}

	private protected float PlayReply( BaseNpc listener )
	{
		if ( listener is Npcs.MountedPawn pawn ) return pawn.AnswerPetition( Reply );
		PlayReply( (int)Reply, listener );
		return Replies[(int)Reply].Duration;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	protected void PlayReply( int reply, BaseNpc npc )
	{
		if ( Application.IsDedicatedServer || !npc.IsValid() ) return;
		var file = Replies[reply].LoadSound();
		if ( !npc.Renderer.IsValid() )
		{
			PlayAt( file, npc.EyePosition );
			return;
		}

		PawnVoice.Speak( npc, file );
	}

	protected BaseNpc FindListener( Vector3 forward )
	{
		var ray = new Ray( AimRay.Position + Rotation.LookAt( forward ) * FireOffset, forward );
		var hit = BulletTrace( ray, Reach, 0 ).Run();
		var listener = hit.GameObject?.GetComponentInParent<BaseNpc>();
		if ( !listener.IsValid() || listener.Health <= 0 || listener.GameObject == Attacker )
		{
			listener = null;
			float closest = 4 * AskRadius * AskRadius;
			foreach ( var obj in Scene.FindInPhysics( new Sphere( hit.EndPosition, AskRadius ) ) )
			{
				if ( obj.GetComponentInParent<BaseNpc>() is not { Health: > 0 } npc || npc.GameObject == Attacker ) continue;
				var center = npc is Npcs.MountedPawn mounted ? mounted.CollisionCenter : npc.GetComponent<Collider>()?.GetWorldBounds().Center ?? npc.EyePosition;
				float distance = center.DistanceSquared( hit.EndPosition );
				if ( distance >= closest || (center - ray.Position).Normal.Dot( forward ) <= 0.2f ) continue;
				if ( !CanSee( npc, hit.EndPosition, center ) || !CanSee( npc, ray.Position, center ) ) continue;
				listener = npc;
				closest = distance;
			}
		}
		if ( listener is Npcs.MountedPawn pawn )
			return pawn.HearDonationRequest( Attacker ) ? listener : null;
		return CanAnswer( listener ) ? listener : null;
	}

	static bool CanAnswer( BaseNpc npc ) => npc.IsValid() && npc.Health > 0
		&& (npc is not Npcs.MountedPawn pawn || pawn.CanConverse);

	protected bool PaysAttention( BaseNpc npc, Ray ray )
	{
		if ( !CanAnswer( npc ) || npc.GameObject == Attacker ) return false;
		var delta = npc.EyePosition - ray.Position;
		return delta.Length <= 600 * Units.InchesPerUnit && delta.Normal.Dot( ray.Forward ) > PlayerViewCone && CanSee( npc, ray.Position, npc.EyePosition );
	}

	bool CanSee( BaseNpc npc, Vector3 from, Vector3 to )
	{
		return !Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( Attacker )
			.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run().Hit;
	}
}

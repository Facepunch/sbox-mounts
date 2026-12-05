using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public abstract partial class BystanderRequest : RequestGesture
{
	[Property] public Vector3 FireOffset { get; set; }
	[Property] public float Reach { get; set; }
	[Property] public float AskRadius { get; set; }

	[Property] public SpeechLine[] Replies { get; set; }

	private protected float PetitionReply( PetitionAnswer answer, BaseNpc listener )
	{
		if ( listener is Npcs.MountedPawn pawn ) return pawn.AnswerPetition( answer );
		PlayReply( (int)answer, listener );
		return Replies[(int)answer].Duration;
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

		var voice = npc.Renderer.SpeakSound( file, mouth: npc.GameObject );
		if ( !voice.IsValid() ) return;
		voice.Position = npc.EyePosition;
		voice.LocalTransform = new Transform( npc.WorldTransform.PointToLocal( voice.Position ) );
	}

	protected BaseNpc FindListener( Vector3 forward )
	{
		var ray = new Ray( AimRay.Position + Rotation.LookAt( forward ) * FireOffset, forward );
		var hit = BulletTrace( ray, Reach, 0 ).Run();
		var listener = hit.GameObject?.GetComponentInParent<BaseNpc>();
		if ( !listener.IsValid() || listener.Health <= 0 )
		{
			listener = null;
			float closest = AskRadius;
			foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			{
				float distance = npc.EyePosition.Distance( hit.EndPosition );
				if ( distance >= closest || npc.Health <= 0 || npc.GameObject == Attacker ) continue;
				if ( (npc.EyePosition - ray.Position).Normal.Dot( forward ) <= 0.2f || !CanSee( npc, ray.Position ) ) continue;
				listener = npc;
				closest = distance;
			}
		}
		return CanAnswer( listener ) ? listener : null;
	}

	static bool CanAnswer( BaseNpc npc ) => npc.IsValid() && npc.Health > 0
		&& (npc is not Npcs.MountedPawn pawn || pawn.CanConverse);

	protected bool PaysAttention( BaseNpc npc, Ray ray )
	{
		if ( !CanAnswer( npc ) || npc.GameObject == Attacker ) return false;
		var delta = npc.EyePosition - ray.Position;
		return delta.Length <= 600 * Units.InchesPerUnit && delta.Normal.Dot( ray.Forward ) > 0.5f && CanSee( npc, ray.Position );
	}

	bool CanSee( BaseNpc npc, Vector3 from )
	{
		return !Scene.Trace.Ray( from, npc.EyePosition ).IgnoreGameObjectHierarchy( Attacker )
			.IgnoreGameObjectHierarchy( npc.GameObject ).WithoutTags( "trigger" ).Run().Hit;
	}
}

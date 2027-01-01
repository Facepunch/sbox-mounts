using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;

namespace Prey;

/// <summary>What a Typhon's moves do. Host only, all of it.</summary>
public sealed partial class Typhon
{
	/// <summary>Seconds that a swing goes on hitting.</summary>
	const float SwingLasts = 0.25f;

	int hitsDone;
	bool burst;
	readonly HashSet<GameObject> struck = new();

	/// <summary>Where a burst is going to be, and what's about to be thrown.</summary>
	Vector3 aimedAt;
	GameObject held;

	/// <summary>How much further than its animation a move has to carry it, to get where it's going.</summary>
	float stretch;

	void Begin( Move move, GameObject target )
	{
		Movement?.Stop();
		// A player may aim at nobody, or at what's far away
		aimedAt = target.IsValid() ? target.WorldPosition : Below( Aim );
		var to = (aimedAt - WorldPosition).WithZ( 0 ).ClampLength( move.Far * 1.25f * Space.Metre );
		if ( !target.IsValid() )
			aimedAt = Below( (WorldPosition + to).WithZ( aimedAt.z + 40 ) );
		stretch = 1;
		held = null;

		switch ( move.Kind )
		{
			case MoveKind.Leap:
			{
				// Thrown so that it comes down on them as the animation ends, wherever they're heading
				if ( to.Length > 1 )
					WorldRotation = Rotation.LookAt( to.Normal );
				float time = MathF.Max( Assets.Rig.LengthOf( move ) * 0.8f, 0.35f );
				var ahead = (target.IsValid() ? VelocityOf( target ) : Vector3.Zero).WithZ( 0 ) * time * 0.6f;
				var there = to + ahead.ClampLength( 120 );
				// Out over an edge, a player still wants to get off the ground
				float up = Math.Clamp( aimedAt.z + 24 - WorldPosition.z, target.IsValid() ? -200 : 0, 120 );
				float gravity = MathF.Max( -Scene.PhysicsWorld.Gravity.z, 100 );
				Throw( (there / time).WithZ( up / time + gravity * time / 2 ) );
				break;
			}

			case MoveKind.Wall:
				BeginWall( move );
				break;

			case MoveKind.Shift:
			{
				if ( to.Length > 1 )
					WorldRotation = Rotation.LookAt( to.Normal );
				// It stops a little short of them
				float carries = animator.MotionBetween( 0, animator.LastBegins ).Position.Length;
				stretch = Math.Clamp( (to.Length - 2.2f * Space.Metre) / MathF.Max( carries, 20 ), 0, 8 );
				break;
			}

			case MoveKind.Blast when move.Far > move.Radius:
				// Under their feet, with a moment to get away
				TyphonEffects.Warn( Scene, aimedAt, move.Radius * Space.Metre );
				break;

			case MoveKind.Throw:
				held = SomethingToThrow( target );
				break;

			case MoveKind.Feed:
				BeginFeed( target );
				break;

			case MoveKind.Double:
				Part( target );
				break;
		}
	}

	/// <summary>Carries out the current move: goes where it goes, hits what it hits, and ends it once it's done.</summary>
	void Act( float delta )
	{
		var move = current;
		float from = previousAge, to = animator.Age;
		if ( move.Kind == MoveKind.Leap )
		{
			ActLeap( move );
			return;
		}
		if ( move.Kind == MoveKind.Wall )
		{
			ActWall( move, delta );
			return;
		}
		if ( move.Kind == MoveKind.Feed )
		{
			ActFeed( move );
			return;
		}
		if ( move.Kind == MoveKind.Hold )
		{
			ActHold( delta );
			return;
		}
		if ( move.Kind == MoveKind.Climb )
		{
			ActClimb( move );
			return;
		}
		if ( move.Kind == MoveKind.Escape )
		{
			ActFlight( move, from, to );
			return;
		}

		if ( !Airborne && Kind.Gait == Gait.Ground )
		{
			var motion = animator.MotionBetween( from, to );
			bool parting = TyphonDress.Splits( move );
			// Those that are in the same place would push each other off it
			if ( parting && stays is { } spot )
				WorldTransform = new Transform( spot.Position.WithZ( WorldPosition.z ), spot.Rotation );
			bool rushing = move.Kind == MoveKind.Shift && from < animator.LastBegins;
			Travel( WorldRotation * motion.Position * (rushing ? stretch : 1) );
			if ( move.Kind == MoveKind.Show || move.Side != 0 )
				WorldRotation *= motion.Rotation;
			stays = parting ? new Transform( WorldPosition, WorldRotation ) : null;
		}

		// It keeps turning to them until it commits
		float next = move.Hits.Length > hitsDone ? animator.LastBegins + move.Hits[hitsDone] : -1;
		if ( move.Side != 0 )
		{
			// Its side to them, and then it's off
			if ( Target.IsValid() && to < 0.25f )
				TurnTo( WorldPosition + Rotation.FromYaw( -move.Side ) * (Target.WorldPosition - WorldPosition), delta * 1.5f );
		}
		else if ( (Target.IsValid() || Pilot is not null && move.Kind != MoveKind.Show) && (next < 0 && move.Kind != MoveKind.Show && !Playable || to < next - 0.12f) )
			TurnTo( Target.IsValid() ? Target.WorldPosition : Aim, delta * (move.Kind == MoveKind.Strike ? 0.7f : 1) );
		if ( held.IsValid() )
			Hold( held, delta );

		while ( hitsDone < move.Hits.Length && to >= animator.LastBegins + move.Hits[hitsDone] )
		{
			hitsDone++;
			struck.Clear();
			Hit( move );
			// It may be gone by its own doing
			if ( !IsValid || fallen || current != move )
				return;
		}

		// A limb hits whatever it goes through, not only at the moment it gets there
		if ( hitsDone > 0 && move is { Kind: MoveKind.Strike or MoveKind.Shift, Radius: < 2 } && to < animator.LastBegins + move.Hits[hitsDone - 1] + SwingLasts )
		{
			StrikeAround( move, Middle, BonePosition( move.Bone ), move.Radius * Space.Metre );
			if ( !IsValid || fallen || current != move )
				return;
		}

		if ( !animator.Finished )
			return;
		if ( dying )
		{
			fallen = true;
			FinishDeath();
			return;
		}
		Do( null );
	}

	void ActLeap( Move move )
	{
		if ( move.Name == "grab_leap" && animator.Age > 0.1f )
		{
			if ( CanHold( Target ) && (MiddleOf( Target ) - Middle).WithZ( 0 ).Length < 0.85f * Space.Metre && MathF.Abs( MiddleOf( Target ).z - Middle.z ) < 1.3f * Space.Metre )
			{
				TakeHold( Target );
				return;
			}
			if ( animator.Age > 0.25f && !Airborne )
			{
				Do( Kind.Find( "grab_miss" ) );
				return;
			}
		}
		// The whole of it hits, all the way
		if ( animator.Age > 0.1f && struck.Count == 0 && move.Damage > 0 )
			StrikeAround( move, Middle, Middle + WorldRotation.Forward * Kind.Radius * Space.Metre, move.Radius * Space.Metre );
		if ( animator.Age > 0.25f && (!Airborne || animator.Age > animator.Length + 1.5f) )
			Do( null );
	}

	void Hit( Move move )
	{
		switch ( move.Kind )
		{
			case MoveKind.Strike or MoveKind.Shift:
				// Anything the limb went through on its way there
				var hand = BonePosition( move.Bone );
				StrikeAround( move, move.Radius > 3 ? hand.WithZ( WorldPosition.z ) : Kind.Gait == Gait.Still ? WorldPosition + Vector3.Up * Space.Metre : Middle, hand, move.Radius * Space.Metre );
				if ( Kind.Mass > 1000 )
					TyphonEffects.Slam( Scene, hand.WithZ( WorldPosition.z ), move.Radius, Kind.Gait == Gait.Still );
				break;

			case MoveKind.Show when move.Name == "split":
				Bud( hitsDone );
				break;

			case MoveKind.Show when move.Name == "grab":
				Do( CanHold( Target ) ? Kind.Find( "grab_leap" ) : null, Target );
				break;

			case MoveKind.Call:
				Call();
				break;

			case MoveKind.Shoot:
				Shoot( move );
				break;

			case MoveKind.Blast:
				Explode( move, move.Far > move.Radius ? aimedAt : Middle, GameObject );
				break;

			case MoveKind.Throw:
				Fling( move );
				break;

			case MoveKind.Lift:
				if ( Target.IsValid() && Target.WorldPosition.Distance( WorldPosition ) < move.Far * 1.3f * Space.Metre )
				{
					TyphonBurst.Make( Scene, Target.WorldPosition, 40, BurstLook.Ether, null, TyphonDress.Vortex );
					Hurt( Target, move.Damage, Vector3.Up );
					Push( Target, Vector3.Up * move.Push * Space.Metre );
				}
				break;

			case MoveKind.Spawn:
				Release( move );
				break;

			case MoveKind.Raise:
				if ( Target.IsValid() )
					TyphonGenesis.Begin( this, Target, FindTarget() );
				break;

			case MoveKind.Control:
				if ( CanTake( Target ) )
					Shoot( move );
				break;

			case MoveKind.Shock:
				Shock( move );
				break;

			case MoveKind.Open:
				Prime( Target );
				break;

			case MoveKind.Fear:
				Dread( move );
				break;
		}
	}

	internal Vector3 BonePosition( string bone )
		=> bone is not null && Renderer.IsValid() && Renderer.TryGetBoneTransform( bone, out var at ) ? at.Position : Middle + WorldRotation.Forward * Kind.Distance * Space.Metre;

	/// <summary>Hurts everyone within reach of a line, once a strike.</summary>
	void StrikeAround( Move move, Vector3 from, Vector3 to, float radius )
	{
		float length = from.Distance( to );
		foreach ( var victim in Victims( Scene, (from + to) / 2, length / 2 + radius + 30, this ) )
		{
			var middle = MiddleOf( victim );
			var along = length > 1 ? (to - from) / length : Vector3.Zero;
			var nearest = from + along * Math.Clamp( (middle - from).Dot( along ), 0, length );
			// Someone standing is taller than wide
			var apart = middle - nearest;
			if ( apart.WithZ( MathF.Max( MathF.Abs( apart.z ) - 28, 0 ) ).Length > radius + 14 || !struck.Add( victim ) )
				continue;
			landed++;
			var away = (victim.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
			Hurt( victim, move.Damage, away );
			Push( victim, (away + Vector3.Up * 0.45f) * move.Push * Space.Metre );
		}
	}

	/// <summary>Hurts everyone around a point, less so further out.</summary>
	internal void Explode( Move move, Vector3 at, GameObject spare )
	{
		if ( Kind.Suicidal )
			burst = true;
		float radius = move.Radius * Space.Metre;
		TyphonEffects.Blast( Scene, at, radius, Kind.Aura, Kind.Suicidal, Effects.IsValid() );
		foreach ( var victim in Victims( Scene, at, radius, this ) )
		{
			float far = Math.Clamp( MiddleOf( victim ).Distance( at ) / radius, 0, 1 );
			var away = (MiddleOf( victim ) - at).Normal;
			Hurt( victim, move.Damage * (1 - far * far * 0.6f), away, Kind.Aura == Aura.Fire ? "burn" : null );
			Push( victim, (away.WithZ( 0 ) + Vector3.Up * 0.4f) * move.Push * Space.Metre );
			if ( Kind.Aura == Aura.Electric )
				StunRobot( victim );
		}
		if ( Kind.Suicidal && Health > 0 )
			Health = 0;
	}

	void Shoot( Move move )
	{
		var from = BonePosition( move.Bone ) + WorldRotation.Forward * Kind.Radius * Space.Metre * 1.4f;
		var at = Target.IsValid() ? MiddleOf( Target ) : Pilot is not null ? Aim : from + WorldRotation.Forward * 500;
		TyphonShot.Fire( this, move, from, (at - from).Normal, Target );
	}

	/// <summary>The nearest loose thing that it could throw, that's not in the way of anything.</summary>
	GameObject SomethingToThrow( GameObject target )
	{
		GameObject best = null;
		float nearest = float.MaxValue;
		foreach ( var found in Scene.FindInPhysics( new Sphere( WorldPosition, 9 * Space.Metre ) ) )
		{
			if ( found.GetComponentInParent<Rigidbody>() is not { } body || !CanLift( body ) )
				continue;
			var thing = body.GameObject;
			if ( thing == GameObject || thing == target || thing.GetComponentInParent<PlayerController>() is not null || thing.GetComponentInParent<BaseNpc>() is not null )
				continue;
			float far = thing.WorldPosition.Distance( WorldPosition );
			if ( far < nearest )
				(best, nearest) = (thing, far);
		}
		return best;
	}

	/// <summary>Whether it's a thing no bigger than an armchair. Going by weight says little here: a cardboard box weighs a ton.</summary>
	static bool CanLift( Rigidbody body )
	{
		if ( !body.MotionEnabled || body.IsProxy || body.Mass > 3000 )
			return false;
		var size = body.GameObject.GetBounds().Size;
		return MathF.Max( size.x, MathF.Max( size.y, size.z ) ) < 1.8f * Space.Metre;
	}

	/// <summary>Lifts what it's about to throw.</summary>
	void Hold( GameObject thing, float delta )
	{
		if ( thing.GetComponent<Rigidbody>() is not { } body )
			return;
		var up = WorldPosition + Vector3.Up * 2.2f * Space.Metre;
		var to = thing.WorldPosition.WithZ( up.z ) - thing.WorldPosition;
		body.Velocity = Vector3.Lerp( body.Velocity, to * 4, Math.Clamp( delta * 8, 0, 1 ) );
	}

	void Fling( Move move )
	{
		if ( !Target.IsValid() && Pilot is null )
			return;
		if ( !held.IsValid() || held.GetComponent<Rigidbody>() is not { } body )
		{
			// Nothing about to throw, so it shoves them from afar
			if ( Target.IsValid() && Target.WorldPosition.Distance( WorldPosition ) < 10 * Space.Metre )
			{
				var away = (Target.WorldPosition - WorldPosition).WithZ( 0 ).Normal;
				Hurt( Target, 5, away );
				Push( Target, (away + Vector3.Up * 0.5f) * 6 * Space.Metre );
			}
			return;
		}

		const float speed = 26 * Space.Metre;
		var at = Target.IsValid() ? MiddleOf( Target ) : Aim;
		float time = at.Distance( body.WorldPosition ) / speed;
		if ( Target.IsValid() )
			at += VelocityOf( Target ) * time * 0.7f;
		float gravity = MathF.Max( -Scene.PhysicsWorld.Gravity.z, 0 );
		body.Velocity = ((at - body.WorldPosition) / MathF.Max( time, 0.05f )).WithZ( (at.z - body.WorldPosition.z) / MathF.Max( time, 0.05f ) + gravity * time / 2 );
		body.AngularVelocity = Vector3.Random * 6;
		// It may still be on its way from the last time
		held.GetComponent<TyphonThrown>()?.Destroy();
		held.AddComponent<TyphonThrown>().Set( this, move.Damage );
		held = null;
	}

	/// <summary>Moves it over the ground, up to whatever is in the way.</summary>
	static readonly string[] alive = { "trigger", "player", "npc" }, fleshly = { "trigger", "player", "npc", "ragdoll" };

	/// <summary>Where one that's parting from others is, and nowhere else, and which way it faces.</summary>
	Transform? stays;

	void Travel( Vector3 step )
	{
		float length = step.Length;
		if ( length < 0.01f )
			return;
		float radius = Kind.Radius * Space.Metre * 0.8f;
		var from = WorldPosition + Vector3.Up * (radius + 18);
		var wall = Scene.Trace.Sphere( radius, from, from + step ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( pinned ? fleshly : alive ).Run();
		var to = WorldPosition + step * (wall.StartedSolid ? 0 : wall.Fraction);
		var ground = Scene.Trace.Ray( to + Vector3.Up * 24, to - Vector3.Up * 24 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( pinned ? fleshly : alive ).Run();
		if ( !ground.Hit )
			// Over the edge isn't where it wants to go
			return;
		WorldPosition = to.WithZ( ground.HitPosition.z );
		GetComponent<NavMeshAgent>()?.SetAgentPosition( WorldPosition );
	}

	void TurnTo( Vector3 at, float delta )
	{
		var to = (at - WorldPosition).WithZ( 0 );
		if ( to.Length > 1 )
			WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( to.Normal ), Math.Clamp( delta * Kind.Turn, 0, 1 ) );
	}

	/// <summary>Typhon leave each other alone, other than those that players play as. Those are only paid back.</summary>
	internal bool IsFoe( Typhon other )
		=> other != this && other.Maker != GameObject && (Playable || other.Playable && grudge == other.GameObject);

	/// <summary>Everyone around a point that one would hurt: not its own kind, unless a player has one turn on them.</summary>
	internal static IEnumerable<GameObject> Victims( Scene scene, Vector3 at, float radius, Typhon by )
	{
		var seen = new HashSet<GameObject>();
		foreach ( var found in scene.FindInPhysics( new Sphere( at, radius ) ).ToArray() )
		{
			if ( found.GetComponentInParent<Component.IDamageable>() is not Component hurt || !hurt.IsValid() )
				continue;
			// Whoever is inside a Typhon is that Typhon
			if ( hurt.GetComponentInParent<Typhon>() is { } typhon )
			{
				if ( by?.IsFoe( typhon ) == true && !typhon.dying && seen.Add( typhon.GameObject ) )
					yield return typhon.GameObject;
				continue;
			}
			// Corrupted robots are as good as Typhon
			if ( hurt.GetComponentInParent<Robot>() is { IsCorrupted: true } robot && by is not null && (robot.Master == by || !by.Playable) )
				continue;
			// It keeps whom it has taken over
			if ( hurt.GetComponentInParent<TyphonThrall>() is { } thrall && by is not null && (thrall.Master == by || !by.Playable) )
				continue;
			// A player's parts are all one
			var whole = hurt.GetComponentInParent<PlayerController>()?.GameObject ?? hurt.GameObject;
			if ( whole != by?.Friend && seen.Add( whole ) )
				yield return whole;
		}
	}

	internal static Vector3 MiddleOf( GameObject target )
		=> target.GetComponent<Robot>() is { } robot ? robot.Middle : target.WorldPosition + Vector3.Up * (target.GetComponent<PlayerController>() is { } player ? player.CurrentHeight * 0.55f : target.GetComponent<BaseNpc>() is { } npc ? npc.EyeHeight * 0.6f : 0);

	internal static Vector3 VelocityOf( GameObject target )
		=> target.GetComponent<PlayerController>() is { } player ? player.Velocity : target.GetComponent<Rigidbody>() is { } body ? body.Velocity : Vector3.Zero;

	/// <summary>Only a player's own machine can move them.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PushPlayer( PlayerController player, Vector3 velocity )
	{
		if ( player.IsValid() && !player.IsProxy && player.Body.IsValid() )
			player.Body.Velocity += velocity;
	}

	/// <summary>Electricity puts robots out for a while.</summary>
	internal static void StunRobot( GameObject target )
	{
		if ( target.IsValid() && target.GetComponent<Robot>() is { } robot )
			robot.Stun( robot.StunLasts );
	}

	/// <param name="how">Such as "burn", which sets most of them on fire.</param>
	internal void Hurt( GameObject target, float damage, Vector3 direction, string how = null )
	{
		if ( !target.IsValid() || damage <= 0 )
			return;
		var hurt = target.GetComponentInParent<IDamageable>() ?? target.GetComponentInChildren<IDamageable>();
		hurt?.OnDamage( new DamageInfo( damage, GameObject, null ) { Position = MiddleOf( target ), Origin = Middle, Normal = direction, Tags = how is null ? new TagSet() : new TagSet { how } } );
	}

	/// <summary>Is pushed itself, the heavier the less. What hovers slows down again by itself, and doesn't fall.</summary>
	internal void Shove( Vector3 velocity )
	{
		velocity *= Math.Clamp( 80 / Kind.Mass, 0, 1.5f );
		if ( velocity.Length < 20 || Kind.Gait == Gait.Still )
			return;
		if ( Kind.Gait == Gait.Hover )
		{
			if ( Playable )
				drift += velocity;
			else if ( GetComponent<FlyingLayer>() is { } flying )
				flying.Velocity += velocity;
		}
		else if ( velocity.Length > 150 && !Airborne )
		{
			Throw( velocity );
		}
	}

	internal void Push( GameObject target, Vector3 velocity )
	{
		if ( !target.IsValid() || velocity.Length < 20 )
			return;
		if ( target.GetComponent<PlayerController>() is { } player )
		{
			PushPlayer( player, velocity );
		}
		else if ( target.GetComponent<Typhon>() is { } typhon )
		{
			typhon.Shove( velocity );
		}
		else if ( target.GetComponent<Robot>() is { } robot )
		{
			robot.Shove( velocity );
		}
		else if ( target.GetComponent<BaseNpc>() is { } npc )
		{
			if ( velocity.Length > 150 )
				npc.Launch( velocity );
		}
		else if ( target.GetComponentInParent<Rigidbody>() is { } body && !body.IsProxy )
		{
			body.Velocity += velocity * Math.Clamp( 80 / MathF.Max( body.Mass, 1 ), 0, 1.5f );
		}
	}
}

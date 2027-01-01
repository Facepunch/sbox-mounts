using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;

namespace Prey;

/// <summary>How a Greater Mimic gets hold of a player's head, and how Mimics get up on things and down again. The host decides it all.</summary>
public sealed partial class Typhon
{
	/// <summary>Whose head it's on.</summary>
	[Sync( SyncFlags.FromHost )] public GameObject Holds { get; private set; }

	/// <summary>How often they have to press something, and how much it has to be hurt, for it to come off.</summary>
	const int Presses = 7;
	const float Loosens = 14;

	int pressed;
	float loosened;
	TimeUntil holdEnds, nextSqueeze;

	/// <summary>Only players are held, and only one Mimic at a time does that.</summary>
	bool CanHold( GameObject target )
		=> !Playable && target.IsValid() && target.GetComponent<PlayerController>() is not null && target.GetComponentInParent<TyphonSeat>() is null && IsLiveTarget( target ) && !Scene.GetAllComponents<Typhon>().Any( x => x.Holds == target );

	/// <summary>It has got to whom it jumped at.</summary>
	void TakeHold( GameObject target )
	{
		pressed = 0;
		loosened = 0;
		holdEnds = 7;
		nextSqueeze = 0.5f;
		downs.Clear();
		Do( Kind.Find( "grab_hold" ), target );
		Holds = target;
	}

	void ActHold( float delta )
	{
		if ( !Holds.IsValid() || Holds.GetComponent<PlayerController>() is not { } player || !IsLiveTarget( Holds ) )
		{
			LetGo( false );
			return;
		}

		var ahead = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
		WorldPosition = player.WorldPosition + ahead * 0.5f * Space.Metre + Vector3.Up * (player.CurrentHeight - 1.83f * Space.Metre);
		WorldRotation = Rotation.LookAt( -ahead );
		if ( nextSqueeze )
		{
			nextSqueeze = 0.5f;
			landed++;
			Hurt( Holds, 5, -ahead );
			if ( Holds is null )
				return;
		}

		if ( (player.Network.Owner ?? Connection.Local) is { } hands )
		{
			foreach ( var button in new[] { "Jump", "Use", "attack1", "Left", "Right" } )
			{
				if ( Pressed( hands, button ) )
					pressed++;
			}
		}
		if ( pressed >= Presses || loosened >= Loosens || holdEnds )
		{
			LetGo( true );
			return;
		}
		if ( animator.Finished )
			animator.Play( current );
	}

	/// <summary>Comes off them again.</summary>
	/// <param name="thrown">They got it off.</param>
	void LetGo( bool thrown )
	{
		Holds = null;
		var under = Below( WorldPosition + Vector3.Up * 20 );
		WorldPosition = WorldPosition.WithZ( under.z );
		GetComponent<NavMeshAgent>()?.SetAgentPosition( WorldPosition );
		nextStrike = 2;
		Do( thrown ? Kind.Find( "grab_off" ) : null );
	}

	/// <summary>On the machine of whom it's on: they can hardly walk, and don't see much.</summary>
	void UpdateHeldPlayer()
	{
		if ( Application.IsDedicatedServer || !Holds.IsValid() || Holds.GetComponent<PlayerController>() is not { IsProxy: false } player || dying )
			return;
		if ( player.Body.IsValid() )
			player.Body.Velocity = (player.Body.Velocity * 0.25f).WithZ( MathF.Min( player.Body.Velocity.z, 0 ) );
		player.EyeAngles += new Angles( Game.Random.Float( -1, 1 ), Game.Random.Float( -1, 1 ), 0 ) * 40 * Time.Delta;
		if ( Scene.Camera is { } camera )
			camera.Hud.DrawText( "Shake it off! Press Space", 26, Color.White, new Vector2( Screen.Width / 2, Screen.Height * 0.72f ), TextFlag.Center );
	}

	// ---- Down from the air

	TimeSince hangs;

	/// <summary>
	/// The engine doesn't look for the ground under one that has leapt for as long as it goes up at all, even when it's only a
	/// hair's breadth and it has long come to rest. It would never do anything again.
	/// </summary>
	void UpdateLanding()
	{
		if ( Playable || pinned || dying || !IsAirborne || GetComponent<Rigidbody>() is not { } body || body.Velocity.Length > 12 )
			hangs = 0;
		else if ( hangs > 0.4f )
		{
			hangs = 0;
			// To the side as well, as it may be on top of somebody
			body.Velocity = Vector3.Random.WithZ( 0 ).Normal * 70 + Vector3.Down * 40;
		}
	}

	// ---- Up and down

	TimeUntil nextClimb;
	Vector3 climbsFrom, climbsTo;

	/// <summary>
	/// Whether there's something to get up on or down from right ahead, somewhere that it can go on from, and with which move.
	/// </summary>
	internal Move Ledge( Vector3 way )
	{
		way = way.WithZ( 0 ).Normal;
		if ( Airborne || way.Length < 0.5f )
			return null;
		float radius = Kind.Radius * Space.Metre;
		var here = WorldPosition;
		SceneTraceResult Ray( Vector3 from, Vector3 to ) => Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).IgnoreDynamic().Run();
		bool Fits( Vector3 from, Vector3 to ) => !Scene.Trace.Sphere( radius * 0.8f, from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run().Hit;
		bool GoesOn( Vector3 at ) => Movement?.ProjectPoint( at ) is { } known && known.Distance( at ) < 0.5f * Space.Metre;

		var front = Ray( here + Vector3.Up * 10, here + Vector3.Up * 10 + way * 1.3f * Space.Metre );
		if ( front.Hit )
		{
			if ( front.StartedSolid || MathF.Abs( front.Normal.z ) > 0.35f )
				return null;
			var over = front.HitPosition + way * radius * 1.3f;
			var top = Ray( over.WithZ( here.z + 2.4f * Space.Metre ), over.WithZ( here.z + 8 ) );
			float high = (top.HitPosition.z - here.z) / Space.Metre;
			if ( !top.Hit || top.StartedSolid || top.Normal.z < 0.8f || high is < 0.3f or > 2.3f )
				return null;
			float clear = top.HitPosition.z + radius + 6;
			if ( !Fits( Middle, here.WithZ( clear ) ) || !Fits( here.WithZ( clear ), over.WithZ( clear ) ) || !GoesOn( top.HitPosition ) )
				return null;
			(climbsFrom, climbsTo) = (here, top.HitPosition);
			return Kind.Find( high < 0.65f ? "climb_low" : high < 1.5f ? "climb_medium" : "climb_high" );
		}

		var beyond = here + way * 1.3f * Space.Metre;
		var under = Ray( beyond + Vector3.Up * 10, beyond - Vector3.Up * 2.7f * Space.Metre );
		float low = (here.z - under.HitPosition.z) / Space.Metre;
		if ( !under.Hit || under.StartedSolid || under.Normal.z < 0.8f || low < 0.5f || !GoesOn( under.HitPosition ) )
			return null;
		// A drop, and not a slope or stairs
		var edge = Ray( here + way * 0.65f * Space.Metre + Vector3.Up * 10, here + way * 0.65f * Space.Metre - Vector3.Up * 3 * Space.Metre );
		if ( edge.Hit && MathF.Abs( (here.z - edge.HitPosition.z) / Space.Metre - low * 0.5f ) < low * 0.3f || !Fits( Middle, beyond.WithZ( Middle.z ) ) )
			return null;
		(climbsFrom, climbsTo) = (here, under.HitPosition);
		return Kind.Find( low < 1 ? "down_low" : low < 1.9f ? "down_medium" : "down_high" );
	}

	/// <summary>A way up to whom it's after or down to them, if that's right ahead. It doesn't look all the time.</summary>
	Move LedgeTowards( GameObject target )
	{
		if ( !nextClimb )
			return null;
		nextClimb = 0.3f;
		return Ledge( target.WorldPosition - WorldPosition );
	}

	void ActClimb( Move move )
	{
		var goes = animator.MotionBetween( 0, animator.Age ).Position;
		var all = animator.MotionBetween( 0, animator.Length ).Position;
		var way = (climbsTo - climbsFrom).WithZ( 0 );
		float along = all.x > 1 ? Math.Clamp( goes.x / all.x, 0, 1 ) : 1, up = MathF.Abs( all.z ) > 1 ? goes.z / all.z : along;
		WorldPosition = climbsFrom + way * along + Vector3.Up * (climbsTo.z - climbsFrom.z) * up;
		WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( way.Normal ), Math.Clamp( Time.Delta * 15, 0, 1 ) );
		if ( !animator.Finished )
			return;
		WorldPosition = climbsTo;
		GetComponent<NavMeshAgent>()?.SetAgentPosition( WorldPosition );
		nextClimb = Game.Random.Float( 1.5f, 4 );
		Do( null );
	}
}

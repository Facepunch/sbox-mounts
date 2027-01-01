using System;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Prey;

/// <summary>
/// How there come to be more Mimics: one gets on the face of somebody dead, drains what they were, and parts into several.
/// What's left is a dry husk. The host decides it, and what's seen of it is everywhere.
/// </summary>
public sealed partial class Typhon
{
	/// <summary>With this many Mimics about, none makes more.</summary>
	const int MostMimics = 10;

	/// <summary>How far a Mimic goes for a body, and how long it takes to get on it, in seconds.</summary>
	const float Smells = 22, Springs = 0.3f;

	TimeUntil nextFeed;

	/// <summary>Whom it's at. Host only.</summary>
	internal GameObject Meal { get; private set; }

	TyphonFeast feast;
	Vector3 cameFrom;
	bool withered;

	static int Mimics( Scene scene ) => scene.GetAllComponents<Typhon>().Count( x => x.Kind is { Mimics: true } && !x.dying );

	/// <summary>Whether somebody else is at a body already, or there's nothing left of it.</summary>
	bool IsSpent( GameObject body ) => body.GetComponent<TyphonHusk>() is not null || Scene.GetAllComponents<Typhon>().Any( x => x != this && x.Meal == body );

	/// <summary>Someone dead to make more of itself from, while nobody is there to fight.</summary>
	BaseSchedule WantsToFeed( GameObject foe )
	{
		if ( !Kind.Mimics || foe is not null || !nextFeed || Disguise is not null || Kind.Find( "feed" ) is not { } feed )
			return null;
		nextFeed = 1.5f;
		if ( Mimics( Scene ) >= MostMimics || BodyNear( WorldPosition, Smells * Space.Metre ) is not { } body )
			return null;
		// If it can't get there after all, it has other things to do first
		nextFeed = 8;
		return Cast( feed, body );
	}

	void BeginFeed( GameObject body )
	{
		Meal = body;
		withered = false;
		cameFrom = WorldPosition;
		feast = TyphonFeast.Begin( this, body );
		// The engine doesn't have creatures knock each other over, and so neither does this one
		body.Tags.Add( Alive );
	}

	const string Alive = "npc";

	/// <summary>Has a body be no more than that again, once nobody is at it.</summary>
	internal static bool LetGo( GameObject body )
	{
		if ( body.Scene.GetAllComponents<Typhon>().Any( x => x.Meal == body || (x.pinned || x.bornInOthers) && x.WorldPosition.Distance( body.WorldPosition ) < 6 * Space.Metre ) )
			return false;
		body.Tags.Remove( Alive );
		return true;
	}

	/// <summary>It's on them, and holds on however they lie.</summary>
	void ActFeed( Move move )
	{
		if ( !Meal.IsValid() )
		{
			EndFeed();
			Do( null );
			return;
		}
		if ( GetComponent<Rigidbody>() is { } held )
			held.Velocity = Vector3.Zero;
		var head = TyphonFeast.HeadOf( Meal );
		var chest = TyphonGenesis.MiddleOf( Meal );
		var along = (head - chest).WithZ( 0 );
		along = along.Length > 4 ? along.Normal : WorldRotation.Forward;
		var ground = Scene.Trace.Ray( head + Vector3.Up * 20, head - Vector3.Up * 60 ).IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( Meal ).WithoutTags( "trigger", "player", "npc", "ragdoll" ).IgnoreDynamic().Run();
		// Above the chest, and into the face
		var at = (head - along * 0.22f * Space.Metre).WithZ( ground.Hit ? ground.HitPosition.z : head.z - 6 );
		float there = Math.Clamp( animator.Age / Springs, 0, 1 );
		WorldPosition = Vector3.Lerp( cameFrom, at, there * there * (3 - 2 * there) ) + Vector3.Up * MathF.Sin( there * MathF.PI ) * 0.45f * Space.Metre;
		WorldRotation = Rotation.Slerp( WorldRotation, Rotation.LookAt( along ), Math.Clamp( Time.Delta * 12, 0, 1 ) );
		GetComponent<NavMeshAgent>()?.SetAgentPosition( WorldPosition );
		// They dry up while it's still at it
		if ( !withered && animator.Age > animator.Length * 0.34f )
		{
			withered = true;
			TyphonHusk.Wither( Meal, 2.4f );
		}
		if ( animator.Finished )
			Multiply();
	}

	/// <summary>Something came between, or it's done.</summary>
	void EndFeed()
	{
		if ( feast.IsValid() )
			feast.DestroyGameObject();
		var body = Meal;
		(feast, Meal) = (null, null);
		// Otherwise what's left of them sees to it
		if ( body.IsValid() && body.GetComponent<TyphonHusk>() is null )
			LetGo( body );
	}

	/// <summary>
	/// It has had enough, and gets off to where there's room. There it's seen to come apart, and the others come to be in it.
	/// </summary>
	void Multiply()
	{
		var body = Meal;
		EndFeed();
		TyphonHusk.Wither( body, 0.3f );
		nextFeed = Game.Random.Float( 25, 40 );
		Do( Kind.Find( "split" ) );
		EndCurrentSchedule();
		stays = null;

		// To one side of them, or whichever way there's most room
		var hop = animator.MotionBetween( 0, 1.2f ).Position;
		var ahead = WorldRotation;
		float most = -1, room = hop.Length + 1.2f * Space.Metre;
		var from = WorldPosition + Vector3.Up * 24;
		foreach ( float turn in new[] { 90f, -90, 45, -45, 135, -135, 0, 180 } )
		{
			var way = ahead * Rotation.FromYaw( turn );
			var wall = Scene.Trace.Sphere( 10, from, from + way.Forward * room ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( fleshly ).Run();
			float far = wall.StartedSolid ? 0 : wall.Distance;
			var there = from + way.Forward * hop.Length;
			// And something to stand on
			if ( far < most + 8 || !Scene.Trace.Ray( there, there - Vector3.Up * 60 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( fleshly ).Run().Hit )
				continue;
			most = far;
			WorldRotation = Rotation.FromYaw( way.Yaw() - MathF.Atan2( hop.y, hop.x ).RadianToDegree() );
		}
	}

	bool pinned, bornInOthers;
	TimeSince sincePinned = 100;

	/// <summary>It's on a body, or in the midst of others like it. Being brushed by those isn't to hurt it.</summary>
	bool IsKnock( Component.IDamageable.DamageEvent e )
		=> (pinned || bornInOthers || sincePinned < 1 || Meal is not null) && e.DamageInfo?.Tags is { } tags && (tags.Has( "impact" ) || tags.Has( "crush" ) || tags.Has( "fall" ));

	/// <summary>
	/// It's on a body, or several are in the same place for a while, and nothing is to push them off or knock them over. Shots still
	/// hit them.
	/// </summary>
	void Pin( bool on )
	{
		if ( Playable || pinned == on || GetComponent<Rigidbody>( true ) is not { } body )
			return;
		pinned = on;
		sincePinned = 0;
		// Not just held still: the engine lets go of one that it hasn't seen on the ground yet
		body.Enabled = !on;
		// Its way finding would draw it back to where it left the floor
		if ( GetComponent<NavMeshAgent>( true ) is { } agent )
			agent.UpdatePosition = !on;
		if ( !on )
			body.Velocity = body.AngularVelocity = Vector3.Zero;
	}

	/// <summary>One more of them comes to be right where it is, or all of them burst apart.</summary>
	void Bud( int which )
	{
		if ( which > 3 )
		{
			TyphonBurst.Make( Scene, Middle, 40, BurstLook.Ink, "Play_Mimic_Appear", TyphonDress.Pops );
			return;
		}
		if ( Mimics( Scene ) >= MostMimics )
			return;
		TyphonBurst.Make( Scene, Middle, 40, BurstLook.Ink, which == 1 ? "Play_Mimic_mvmt_MorphIn" : "Play_Mimic_Glitch", TyphonBurst.Own );
		// All of the kind that they come from, but a lesser one
		var kind = TyphonKind.Get( "mimic" );
		var made = TyphonPrefab.Create( kind, false, new Transform( WorldPosition, WorldRotation ) );
		var other = made.GetComponent<Typhon>();
		other.bornInOthers = true;
		other.Opening = kind.Find( $"split_{which}" );
		other.nextFeed = Game.Random.Float( 20, 45 );
		(other.Maker, other.Friend) = (null, Friend);
		// Those that come of a player's are on its side
		if ( Playable )
			Belongs( other, null );
		made.NetworkSpawn();
	}
}

/// <summary>What's seen and heard of a Mimic that's draining somebody, and what that does to the body.</summary>
public sealed class TyphonFeast : Component
{
	GameObject body;
	Typhon maker;
	TimeSince age;
	TimeUntil nextPuff, nextJolt, nextSound;
	bool drained;

	/// <summary>When what's left of them runs out of their head, in seconds.</summary>
	const float Drains = 4.6f;

	/// <summary>Host only.</summary>
	internal static TyphonFeast Begin( Typhon maker, GameObject body )
	{
		var go = maker.Scene.CreateObject( true );
		go.Name = "Typhon feast";
		go.Flags |= GameObjectFlags.NotSaved;
		go.WorldPosition = HeadOf( body );
		var feast = go.AddComponent<TyphonFeast>();
		(feast.maker, feast.body) = (maker, body);
		go.NetworkSpawn();
		return feast;
	}

	/// <summary>Where the head of a body is.</summary>
	internal static Vector3 HeadOf( GameObject body )
	{
		if ( body.GetComponentInChildren<ModelPhysics>() is { } physics && physics.Renderer is { } renderer && renderer.IsValid() && renderer.Model is { } model
			&& model.Bones.AllBones.Where( x => x.Name.Contains( "head", StringComparison.OrdinalIgnoreCase ) ).MinBy( x => x.Name.Length ) is { } head && renderer.TryGetBoneTransform( head.Name, out var at ) )
			return at.Position;
		return TyphonGenesis.MiddleOf( body );
	}

	protected override void OnStart()
	{
		(age, nextPuff, nextSound) = (0, 0.3f, 0.2f);
	}

	protected override void OnUpdate()
	{
		if ( !Application.IsHeadless )
		{
			if ( nextPuff )
			{
				nextPuff = 1.1f;
				EffectPlayer.At( Scene, new Transform( WorldPosition, Rotation.LookAt( Vector3.Up ) ), GameObject, 1.1f, 1, TyphonDress.Husk );
			}
			if ( !drained && age > Drains )
			{
				drained = true;
				EffectPlayer.At( Scene, new Transform( WorldPosition, Rotation.LookAt( Vector3.Up ) ), GameObject, 1.3f, 1, TyphonDress.Drains, TyphonDress.Absorbs );
			}
			if ( nextSound )
			{
				nextSound = Game.Random.Float( 0.6f, 1.3f );
				TyphonSpot.Leave( Scene, WorldPosition, new[] { "Play_Mimic_Glitch" } );
			}
		}
		if ( IsProxy )
			return;
		if ( !body.IsValid() || !maker.IsValid() || maker.Dying || maker.Meal != body )
		{
			DestroyGameObject();
			return;
		}
		WorldPosition = HeadOf( body );
		if ( !nextJolt || age < 0.3f || body.GetComponentInChildren<ModelPhysics>() is not { } physics )
			return;
		// It's pulled up by the face, and shaken
		nextJolt = Game.Random.Float( 0.12f, 0.4f );
		foreach ( var part in physics.Bodies )
		{
			if ( !part.Component.IsValid() )
				continue;
			float far = part.Component.WorldPosition.Distance( WorldPosition ) / Space.Metre;
			part.Component.Velocity += (Vector3.Up * Game.Random.Float( 20, 55 ) + Vector3.Random * 28) * Math.Clamp( 1.1f - far, 0.1f, 1 );
		}
	}
}

/// <summary>What's left of somebody a Mimic has drained: it goes dark and dry. Every machine sees to it by itself.</summary>
public sealed class TyphonHusk : Component
{
	static readonly Color dry = new( 0.085f, 0.077f, 0.074f );
	TimeSince age;
	TimeUntil look = 1;
	bool free;
	float lasts;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Wither( GameObject body, float lasts )
	{
		if ( !body.IsValid() || body.GetComponent<TyphonHusk>() is not null )
			return;
		OwnPart.AddTo<TyphonHusk>( body ).lasts = MathF.Max( lasts, 0.05f );
	}

	protected override void OnStart() => age = 0;

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && !free && look )
		{
			look = 0.5f;
			free = Typhon.LetGo( GameObject );
		}
		if ( age > lasts + 1 )
			return;
		var tint = Color.Lerp( Color.White, dry, Math.Clamp( age / lasts, 0, 1 ) );
		foreach ( var renderer in GetComponentsInChildren<SkinnedModelRenderer>() )
			renderer.Tint = tint;
	}
}

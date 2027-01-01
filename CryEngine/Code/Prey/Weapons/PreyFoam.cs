using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Prey.Maps;

namespace Prey;

/// <summary>A blob of foam on its way. Every machine has its own, and only the host's leaves anything behind.</summary>
[Hide]
public sealed class GlooBlob : Component
{
	const float Speed = 24 * Space.Metre, Lasts = 2.5f;
	Vector3 velocity;
	GameObject by;
	TimeSince age;

	internal static void Launch( Scene scene, Vector3 from, Vector3 to, GameObject by )
	{
		var go = scene.CreateObject( false );
		go.Name = "GLOO";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = from;
		go.WorldRotation = Rotation.Random;
		go.WorldScale = 0.09f;
		var blob = go.AddComponent<GlooBlob>();
		// It falls a little on its way, and still gets there
		float takes = MathF.Min( from.Distance( to ) / Speed, 1 );
		(blob.velocity, blob.by) = ((to - from).Normal * Speed + Vector3.Up * Falls * takes * 0.5f, by);
		go.Enabled = true;
	}

	const float Falls = 260;

	protected override void OnStart()
	{
		age = 0;
		if ( !Application.IsHeadless )
			_ = Dress();
	}

	async Task Dress()
	{
		if ( PreyGameMount.Current is { } host && await host.GetFoam() is { } model && IsValid )
		{
			var shown = AddComponent<ModelRenderer>();
			shown.Model = model;
			shown.RenderType = ModelRenderer.ShadowRenderType.Off;
		}
	}

	protected override void OnFixedUpdate()
	{
		velocity += Vector3.Down * Falls * Time.Delta;
		var next = WorldPosition + velocity * Time.Delta;
		var trace = Scene.Trace.Ray( WorldPosition, next ).Radius( 2.5f ).WithoutTags( "trigger", "playerclip", "debris" ).UseHitboxes();
		if ( by.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( by );
		var hit = trace.Run();
		if ( hit.Hit )
		{
			Land( hit );
			DestroyGameObject();
			return;
		}
		WorldPosition = next;
		WorldScale = MathF.Min( 0.09f + age * 0.25f, 0.17f );
		if ( age > Lasts )
			DestroyGameObject();
	}

	void Land( SceneTraceResult hit )
	{
		var npc = hit.GameObject?.GetComponentInParent<BaseNpc>();
		if ( !Application.IsDedicatedServer )
		{
			EffectPlayer.Burst( Scene, hit.HitPosition, hit.Normal, "PlayerWeapons.GooGun.Goo.Splashing_01" );
			TyphonSpot.Leave( Scene, hit.HitPosition, new[] { "Play_Goo_Splat" } );
			if ( npc.IsValid() )
				GlooSkin.Add( npc, hit.HitPosition );
		}
		if ( !Networking.IsHost )
			return;
		if ( npc.IsValid() )
			GlooCoat.Cover( npc );
		// Nor does it set on who has fallen
		else if ( hit.GameObject?.GetComponentInParent<PlayerController>() is null && hit.GameObject?.GetComponentInParent<ModelPhysics>() is null )
			GlooFoam.Place( Scene, hit );
	}
}

/// <summary>Foam that has got hard: something to climb, to hide behind, or to shut a leak with. It comes off with a few blows.</summary>
[Title( "GLOO" ), Category( "Prey" ), Icon( "bubble_chart" ), Hide]
public sealed class GlooFoam : Component, Component.IDamageable
{
	/// <summary>There's no more of it than this, and the oldest goes first.</summary>
	const int Most = 160;
	const float Strength = 18, Least = 0.36f, Largest = 0.5f, Grows = 0.45f;

	static readonly List<GlooFoam> all = new();

	[Sync( SyncFlags.FromHost )] public float Size { get; set; }
	float health, shown;
	bool smashed;
	TimeSince age;
	GameObject ball;

	/// <summary>Host only.</summary>
	internal static void Place( Scene scene, SceneTraceResult hit )
	{
		all.RemoveAll( x => !x.IsValid() || x.Scene != scene );
		// What's sprayed onto the same spot makes more of that
		if ( all.FirstOrDefault( x => x.WorldPosition.Distance( hit.HitPosition ) < 0.24f * Space.Metre ) is { } near )
		{
			near.Size = MathF.Min( near.Size * 1.05f, Largest );
			return;
		}
		while ( all.Count >= Most )
		{
			all[0].GameObject.Destroy();
			all.RemoveAt( 0 );
		}
		var go = new GameObject( false, "GLOO" ) { WorldPosition = hit.HitPosition + hit.Normal * 0.08f * Space.Metre, WorldRotation = Rotation.Random };
		go.Tags.Add( "removable" );
		// It goes along with what it's on
		if ( hit.Body is { BodyType: PhysicsBodyType.Dynamic } && hit.GameObject.IsValid() && hit.GameObject.GetComponentInParent<Rigidbody>() is { } body )
			go.SetParent( body.GameObject );
		var foam = go.AddComponent<GlooFoam>();
		foam.Size = Game.Random.Float( Least, Least + 0.08f );
		go.Enabled = true;
		go.NetworkSpawn();
		all.Add( foam );
	}

	protected override void OnStart()
	{
		(age, health) = (0, Strength);
		_ = Load();
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is not { } host || await host.GetFoam() is not { } model || !IsValid )
			return;
		ball = new GameObject( GameObject, false, "Foam" );
		ball.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		ball.LocalScale = shown = Size * 0.35f;
		ball.AddComponent<ModelRenderer>().Model = model;
		ball.AddComponent<ModelCollider>().Model = model;
		age = 0;
		ball.Enabled = true;
	}

	protected override void OnUpdate()
	{
		if ( !ball.IsValid() )
			return;
		float size = Size * MathX.Lerp( 0.35f, 1, Math.Clamp( age / Grows, 0, 1 ) );
		// It isn't made solid anew for nothing
		if ( MathF.Abs( size - shown ) > Size * 0.12f || age > Grows && size != shown )
			ball.LocalScale = shown = size;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( smashed || damage.Damage <= 0 || !Networking.IsHost )
			return;
		health -= damage.Damage;
		if ( health > 0 )
			return;
		smashed = true;
		Smash( WorldPosition, Size * Space.Metre, damage.Position == default ? Vector3.Zero : (WorldPosition - damage.Position).Normal );
		DestroyGameObject();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Smash( Vector3 at, float radius, Vector3 along )
		=> StationShard.Scatter( Game.ActiveScene, at, radius, along, PreyGameMount.Current?.Station?.GetShards() );
}

/// <summary>A dart of foam rubber.</summary>
[Title( "Foam Dart" ), Category( "Prey" ), Icon( "toys" ), Hide]
public sealed class PreyDart : Component, Component.ICollisionListener
{
	const int Most = 40;
	const float Lasts = 90;
	static readonly List<PreyDart> all = new();
	bool landed;
	TimeSince age;
	GameObject by;

	/// <summary>Host only.</summary>
	internal static void Fire( Scene scene, Vector3 from, Vector3 along, GameObject by )
	{
		var go = scene.CreateObject( false );
		go.Name = "Foam Dart";
		go.WorldPosition = from;
		go.WorldRotation = Rotation.LookAt( along );
		go.Tags.Add( "removable" );
		var model = Model.Load( PropKind.Of( "objects/pickups/ammo/toygun/toygun_dart_pickup.cgf" )?.Uri ?? "" );
		go.AddComponent<ModelRenderer>().Model = model;
		var shape = go.AddComponent<CapsuleCollider>();
		(shape.Radius, shape.Start, shape.End) = (0.6f, Vector3.Backward * 1.2f, Vector3.Forward * 1.2f);
		var body = go.AddComponent<Rigidbody>();
		body.MassOverride = 0.5f;
		// A toy, whatever the engine makes of its speed
		body.EnableImpactDamage = false;
		body.AngularDamping = 3;
		var dart = go.AddComponent<PreyDart>();
		dart.by = by;
		go.Enabled = true;
		// Faster than it gets along in one step, it would go through thin things
		body.EnhancedCcd = true;
		body.Velocity = along * 25 * Space.Metre;
		go.NetworkSpawn();
		all.RemoveAll( x => !x.IsValid() );
		all.Add( dart );
		if ( all.Count > Most )
			all[0].DestroyGameObject();
	}

	protected override void OnStart() => age = 0;

	/// <summary>Whoever is hit by anything fast is hurt by it in s&amp;box, however light it is, so it's slow by the time it gets to them.</summary>
	internal static void Soften( Rigidbody body, GameObject by )
	{
		const float Harmless = 380;
		var velocity = body.Velocity;
		if ( velocity.Length <= Harmless )
			return;
		var from = body.WorldPosition;
		var trace = body.Scene.Trace.Ray( from, from + velocity * MathF.Max( Time.Delta, 0.01f ) * 2.5f ).Radius( 2 ).IgnoreGameObjectHierarchy( body.GameObject ).WithoutTags( "trigger" );
		if ( by.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( by.Root );
		if ( trace.Run() is { Hit: true } hit && hit.GameObject.IsValid() && (hit.GameObject.GetComponentInParent<BaseNpc>() is not null || hit.GameObject.GetComponentInParent<PlayerController>() is not null) )
			body.Velocity = velocity.Normal * Harmless;
	}

	protected override void OnFixedUpdate()
	{
		if ( !landed && !IsProxy && GetComponent<Rigidbody>() is { } body && body.IsValid() )
			Soften( body, by );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( landed || IsProxy || collision.Other.GameObject is not { } other || !other.IsValid() || by.IsValid() && other.Root == by.Root )
			return;
		landed = true;
		Tap( collision.Contact.Point );
		if ( (other.GetComponentInParent<IDamageable>() ?? other.GetComponentInChildren<IDamageable>()) is { } hurt && other.GetComponentInParent<BaseNpc>() is not null )
			hurt.OnDamage( new DamageInfo( 0.5f, by, GameObject ) { Position = collision.Contact.Point } );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void Tap( Vector3 at ) => TyphonSpot.Leave( Scene, at, new[] { "Play_Impact_NarfProjectile" } );

	protected override void OnUpdate()
	{
		if ( !IsProxy && age > Lasts )
			DestroyGameObject();
	}
}

using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey.Maps;

/// <summary>Hardened gloo that somebody has left in the station. It's in the way until it's smashed.</summary>
[Title( "Hardened GLOO" ), Category( "Prey" ), Icon( "bubble_chart" ), Hide]
public sealed class StationGloo : Component, Component.IDamageable, Component.ICollisionListener
{
	// A few swings, or a few bullets for the largest
	const float Strength = 50, Least = 15;

	// What it takes to break some by throwing things at it, in inches a second and kilograms
	const float Hard = 220, Heavy = 8;

	internal StationWorld World;
	float health = -1;
	bool smashed;

	protected override void OnEnabled()
	{
		if ( health < 0 )
			health = MathF.Max( Strength * WorldScale.x, Least );
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( smashed || damage.Damage <= 0 )
			return;
		health -= damage.Damage;
		if ( health > 0 )
			return;
		smashed = true;
		var along = damage.Position == default ? Vector3.Zero : (WorldPosition - damage.Position).Normal;
		if ( World.IsValid() )
			Smash( World.Unmoved( WorldPosition ), World.UnmovedWay( along ) );
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		// Whoever lands on it doesn't go through
		if ( smashed || collision.Other.Body is not { } body || body.Mass < Heavy || collision.Other.GameObject is not { } other || other.GetComponent<StationShard>() is not null || other.GetComponentInParent<PlayerController>() is not null )
			return;
		float speed = MathF.Abs( collision.Contact.NormalSpeed );
		if ( speed > Hard )
			((IDamageable)this).OnDamage( new DamageInfo( (speed - Hard) * MathF.Min( body.Mass / 40, 2 ) * 0.25f, other, null ) { Position = collision.Contact.Point } );
	}

	/// <summary>Everybody has the station's things for themselves, so each of them has to break it.</summary>
	[Rpc.Broadcast]
	static void Smash( Vector3 at, Vector3 along ) => StationWorld.Smash( Game.ActiveScene, at, along );
}

/// <summary>A piece of gloo that's come off. It's soon gone, and in nobody's way until then.</summary>
[Hide]
public sealed class StationShard : Component
{
	const float Lasts = 5, Shrinks = 0.8f;
	const int Most = 48;

	static readonly Queue<StationShard> all = new();
	TimeSince age;
	float size;

	internal static void Scatter( Scene scene, Vector3 at, float radius, Vector3 along, Model[] models )
	{
		if ( Application.IsHeadless )
			return;
		var dust = scene.CreateObject( true );
		dust.Name = "GLOO dust";
		dust.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		dust.WorldPosition = at;
		if ( EffectPlayer.Burst( scene, at, Vector3.Up, TyphonDress.GooBreak ) is null )
			TyphonEffects.Emit( dust, new TyphonEffects.Layer( TyphonEffects.Smoke, new Color( 0.86f, 0.84f, 0.78f ), 0.4f ) { Burst = 14, Rate = 0, Life = 1.1f, Size = radius * 0.9f, Radius = radius * 0.6f, Speed = 60 } );
		dust.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 3;
		TyphonSpot.Leave( scene, at, new[] { "Play_Goo_Shatter" } );
		if ( models is not { Length: > 0 } )
			return;

		bool floats = StationWorld.Floats( scene, at, out _, out _ );
		int count = Math.Clamp( (int)(radius / 5), 3, 8 );
		for ( int i = 0; i < count; i++ )
		{
			// Only the largest have large pieces in them
			var model = models[i < 2 && radius > 18 && models.Length > 2 ? models.Length - 1 - i : i % Math.Min( models.Length, 2 )];
			var away = (Vector3.Random + along * 0.6f).Normal;
			var go = new GameObject( false, "GLOO shard" ) { WorldPosition = at + away * radius * 0.45f, WorldRotation = Rotation.Random };
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.NetworkMode = NetworkMode.Never;
			go.Tags.Add( "debris" );
			var shard = go.AddComponent<StationShard>();
			shard.size = Math.Clamp( radius / 40, 0.35f, 1 ) * Random.Shared.Float( 0.7f, 1.1f );
			go.WorldScale = shard.size;
			go.AddComponent<ModelRenderer>().Model = model;
			go.AddComponent<ModelCollider>().Model = model;
			var body = go.AddComponent<Rigidbody>();
			body.Gravity = !floats;
			go.Enabled = true;
			body.Velocity = away * Random.Shared.Float( 60, 160 ) + along * 60 + Vector3.Up * (floats ? 0 : 50);
			body.AngularVelocity = Vector3.Random * 6;
			all.Enqueue( shard );
		}
		while ( all.Count > Most )
		{
			if ( all.Dequeue() is { } oldest && oldest.IsValid() )
				oldest.DestroyGameObject();
		}
	}

	protected override void OnEnabled() => age = 0;

	protected override void OnUpdate()
	{
		if ( age > Lasts )
			DestroyGameObject();
		else if ( age > Lasts - Shrinks )
			WorldScale = size * MathF.Max( (Lasts - age) / Shrinks, 0.05f );
	}
}

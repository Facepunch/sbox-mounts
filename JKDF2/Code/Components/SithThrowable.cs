using System;
using System.Collections.Generic;
using System.Linq;

namespace SithEngine;

[Title( "Sith Throwable" )]
[Category( "Sith Engine" )]
[Icon( "bomb" )]
[Library( "sith_throwable" )]
public sealed class SithThrowable : Component, Component.IDamageable
{
	[Property] public Vector3 Velocity { get; set; }
	[Property] public Angles AngularVelocity { get; set; }
	[Property] public float Gravity { get; set; } = 800f;
	[Property] public float AirDrag { get; set; } = 0.35f;
	[Property] public float SurfaceDrag { get; set; } = 0.72f;
	[Property] public float SlideFriction { get; set; } = 0f;
	[Property] public float BounceRestitution { get; set; } = 0.52f;
	[Property] public float CollisionRadius { get; set; } = 5f;

	[Property] public bool ExplodeOnSurfaceHit { get; set; }
	[Property] public bool ExplodeOnActorHit { get; set; } = true;
	[Property] public bool StickToSurface { get; set; }
	[Property] public bool OnlyDetonateFromAoeDamage { get; set; }

	[Property] public float FuseSeconds { get; set; } = 3f;
	[Property, Sync] public bool ProximityMode { get; set; }
	[Property] public float ProximityArmDelay { get; set; } = 2.0f;
	[Property] public float ProximityRadius { get; set; } = 120f;
	[Property] public float CountdownLeadTime { get; set; } = 0.55f;

	[Property] public float SplashDamage { get; set; } = 75f;
	[Property] public float SplashRadius { get; set; } = 180f;
	[Property] public float SplashForce { get; set; } = 220f;

	[Property, Sync] public string ModelUrl { get; set; }
	[Property] public string BounceSoundUrl { get; set; }
	[Property] public string StickSoundUrl { get; set; }
	[Property] public string ActivateSoundUrl { get; set; }
	[Property] public string ExplosionSoundUrl { get; set; }
	[Property] public string ImpactSpriteName { get; set; } = "detx.spr";
	[Property] public float ImpactLifetime { get; set; } = 0.8f;
	[Property] public float ImpactBlastTime { get; set; } = 0.7f;
	[Property] public float ImpactLightRadius { get; set; } = 300f;
	[Property] public Color ExplosionColor { get; set; } = new Color( 1f, 0.55f, 0.15f );
	[Property, Sync] public bool EnableStatusLight { get; set; }
	[Property] public GameObject OwnerObject { get; set; }

	[Sync] private bool _stuck { get; set; }
	[Sync] private bool _proximityArmed { get; set; }
	[Sync] private bool _proximityTriggered { get; set; }

	private float _age;
	private float _fuseRemaining;
	private float _lastBounceSoundTime = -10f;
	private float _nextThreatPingTime;
	private bool _countdownPlayed;
	private bool _detonated;
	private Vector3 _surfaceNormal = Vector3.Up;
	private PointLight _statusLight;
	private readonly Dictionary<GameObject, Vector3> _lastActorPositions = new();

	protected override void OnStart()
	{
		_age = 0f;
		_fuseRemaining = MathF.Max( 0.05f, FuseSeconds );
		_countdownPlayed = false;
		_detonated = false;

		GameObject.Tags.Add( "nocollide_props" );

		if ( !string.IsNullOrWhiteSpace( ModelUrl ) )
		{
			var model = Model.Load( ModelUrl );
			if ( model is not null && !model.IsError )
			{
				var mr = GameObject.Components.GetOrCreate<ModelRenderer>();
				mr.Model = model;
			}
		}

		var col = GameObject.Components.GetOrCreate<SphereCollider>();
		col.Radius = MathF.Max( 6f, CollisionRadius );
		col.IsTrigger = false;

		if ( EnableStatusLight )
		{
			_statusLight = GameObject.Components.GetOrCreate<PointLight>();
			_statusLight.Radius = 36f;
			_statusLight.LightColor = new Color( 1f, 0.6f, 0.1f ) * 0.8f;
		}
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || _detonated )
			return;

		if ( OnlyDetonateFromAoeDamage && !damage.Tags.Has( "aoe" ) && !damage.Tags.Has( "explosion" ) )
			return;

		// Match OpenJKDF2 sithWeapon_DamageWeapon: damage > 1 triggers a 250ms fuse for chain reactions.
		if ( damage.Damage > 1f )
			_fuseRemaining = MathF.Min( _fuseRemaining, 0.25f );
	}

	protected override void OnUpdate()
	{
		if ( !_statusLight.IsValid() )
			return;

		if ( _proximityTriggered || (!ProximityMode && _countdownPlayed) )
		{
			bool flash = ((int)(Time.Now * 14f) & 1) == 0;
			_statusLight.LightColor = flash ? new Color( 1f, 0.2f, 0.05f ) * 1.6f : Color.Transparent;
		}
		else if ( _proximityArmed )
		{
			bool blink = ((int)(Time.Now * 4f) & 1) == 0;
			_statusLight.LightColor = blink ? new Color( 1f, 0.12f, 0.08f ) * 1.1f : Color.Transparent;
		}
		else
		{
			bool blink = ((int)(Time.Now * 4f) & 1) == 0;
			_statusLight.LightColor = blink ? new Color( 1f, 0.65f, 0.12f ) * 0.9f : Color.Transparent;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || _detonated )
			return;

		float dt = Time.Delta;
		_age += dt;
		_fuseRemaining -= dt;

		if ( _fuseRemaining <= 0f )
		{
			Detonate( WorldPosition, _surfaceNormal );
			return;
		}

		// Mirror OpenJKDF2 SITH_WF_DECAYEMITSOUNDAWARENESSEVENT: periodically warn nearby NPCs so Dodge/Listen flee live grenades.
		if ( _age >= _nextThreatPingTime )
		{
			_nextThreatPingTime = _age + 0.35f;
			SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.ActiveThreat, WorldPosition, GameObject, 2.0f, GameObject, 0.75f );
		}

		if ( !ProximityMode && !_countdownPlayed && _fuseRemaining <= CountdownLeadTime )
		{
			_countdownPlayed = true;
			if ( !string.IsNullOrWhiteSpace( ActivateSoundUrl ) )
				BroadcastSound( ActivateSoundUrl, WorldPosition, 1f );
		}

		if ( ProximityMode && !_proximityTriggered )
		{
			if ( _age >= ProximityArmDelay )
				_proximityArmed = true;

			if ( UpdateAndCheckProximity() )
			{
				_proximityTriggered = true;
				_fuseRemaining = MathF.Min( _fuseRemaining, MathF.Max( 0.1f, CountdownLeadTime ) );
				if ( !string.IsNullOrWhiteSpace( ActivateSoundUrl ) )
					BroadcastSound( ActivateSoundUrl, WorldPosition, 1f );
			}
		}

		if ( _stuck )
			return;

		Velocity += Vector3.Down * (Gravity * dt);
		if ( AirDrag > 0f )
			Velocity *= MathF.Max( 0f, 1f - AirDrag * dt );

		if ( AngularVelocity != Angles.Zero )
			WorldRotation *= Rotation.From( AngularVelocity * dt );

		float radius = MathF.Max( 1f, CollisionRadius );
		float remainingDt = dt;
		const int maxSubSteps = 3;

		for ( int sub = 0; sub < maxSubSteps && remainingDt > 1e-5f; sub++ )
		{
			var step = Velocity * remainingDt;
			if ( step.LengthSquared <= 1e-6f )
				break;

			var from = WorldPosition;
			var to = from + step;
			var trace = Scene.Trace.Sphere( radius, from, to )
				.WithoutTags( "noclip" )
				.IgnoreGameObjectHierarchy( GameObject );

			if ( OwnerObject.IsValid() && _age < 0.25f )
				trace = trace.IgnoreGameObjectHierarchy( OwnerObject );

			var hit = trace.Run();
			if ( !hit.Hit )
			{
				// Thrown things splash and lose three quarters of their vertical speed entering water, as in JKDF2.
				if ( SithWaterVolume.TryFindCrossing( Scene, from, to, out var waterPoint, out bool enteringWater ) && enteringWater )
				{
					SithWaterVolume.SpawnSplash( Scene, waterPoint, actor: false );
					Velocity = Velocity.WithZ( Velocity.z * SithMoveModeSwim.EntryVerticalScale );
				}

				WorldPosition = to;
				break;
			}

			var normal = hit.Normal.LengthSquared > 1e-4f ? hit.Normal.Normal : Vector3.Up;
			_surfaceNormal = normal;

			bool hitActor = hit.GameObject.IsValid() &&
				(hit.GameObject.Components.GetInAncestorsOrSelf<PlayerController>().IsValid() ||
				 hit.GameObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>().IsValid());

			if ( (hitActor && ExplodeOnActorHit) || (!hitActor && ExplodeOnSurfaceHit) )
			{
				Detonate( hit.EndPosition, normal );
				return;
			}

			if ( StickToSurface )
			{
				_stuck = true;
				Velocity = Vector3.Zero;
				AngularVelocity = Angles.Zero;
				WorldPosition = hit.EndPosition + normal * 2.2f;
				WorldRotation = AlignUpToNormal( normal );

				if ( !string.IsNullOrWhiteSpace( StickSoundUrl ) )
					BroadcastSound( StickSoundUrl, WorldPosition, 0.9f );
				return;
			}

			WorldPosition = hit.EndPosition + normal * 0.05f;
			float prevDt = remainingDt;
			remainingDt *= Math.Clamp( 1f - hit.Fraction, 0f, 1f );

			float normalSpeed = Vector3.Dot( Velocity, normal );
			float impactSpeed = MathF.Abs( normalSpeed );
			var normalVel = normal * normalSpeed;
			var tangentVel = Velocity - normalVel;

			if ( normal.z > 0.7f && impactSpeed < 30f )
			{
				// Settled onto floor: strip downward velocity only and keep slip-sliding along the surface.
				Velocity = tangentVel;
				if ( SlideFriction > 0f )
					Velocity *= MathF.Max( 0f, 1f - SlideFriction * dt );

				if ( hit.Fraction <= 1e-4f && remainingDt >= prevDt * 0.999f )
					remainingDt *= 0.5f;
				continue;
			}

			Velocity = -normalVel * Math.Clamp( BounceRestitution, 0f, 0.95f )
				+ tangentVel * Math.Clamp( SurfaceDrag, 0f, 1f );
			AngularVelocity *= 0.85f;

			if ( impactSpeed > 40f && !string.IsNullOrWhiteSpace( BounceSoundUrl ) && (_age - _lastBounceSoundTime) >= 0.08f )
			{
				_lastBounceSoundTime = _age;
				float vol = Math.Clamp( impactSpeed / 260f, 0.25f, 1f );
				BroadcastSound( BounceSoundUrl, WorldPosition, vol );
			}

			if ( hit.Fraction <= 1e-4f && remainingDt >= prevDt * 0.999f )
				break;
		}
	}

	private bool UpdateAndCheckProximity()
	{
		bool triggered = false;

		foreach ( var pc in Scene.GetAllComponents<PlayerController>() )
		{
			if ( pc.IsValid() && CheckActorProximity( pc.GameObject, pc.WorldPosition + Vector3.Up * 32f ) )
				triggered = true;
		}

		foreach ( var npc in Scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
		{
			if ( npc.IsValid() && CheckActorProximity( npc.GameObject, npc.WorldPosition + Vector3.Up * 32f ) )
				triggered = true;
		}

		return triggered;
	}

	private bool CheckActorProximity( GameObject actorGo, Vector3 currPos )
	{
		bool hadPrev = _lastActorPositions.TryGetValue( actorGo, out var prevPos );
		_lastActorPositions[actorGo] = currPos;

		if ( !hadPrev || !_proximityArmed )
			return false;

		var moveDelta = currPos - prevPos;
		float moveDist = moveDelta.Length;
		if ( moveDist <= 0.05f )
			return false;

		var moveNorm = moveDelta / moveDist;
		float combinedRadius = ProximityRadius + 16f;
		var toMine = WorldPosition - prevPos;
		float prevDist = toMine.Length;

		if ( prevDist >= combinedRadius )
		{
			float v15 = Vector3.Dot( moveNorm, toMine );
			if ( v15 < 0f )
				return false;

			var closest = prevPos + moveNorm * v15;
			float perpDist = closest.Distance( WorldPosition );
			if ( perpDist >= combinedRadius )
				return false;

			float enterDist = v15 - MathF.Sqrt( MathF.Max( 0f, combinedRadius * combinedRadius - perpDist * perpDist ) );
			return enterDist >= 0f && enterDist <= moveDist;
		}

		// Already inside proximity sphere: allow backing straight out along the mine's surface normal / Up axis,
		// while lateral motion along walls or horizontal floor movement triggers detonation.
		float normalMove = Vector3.Dot( moveNorm, _surfaceNormal );
		bool receding = Vector3.Dot( moveNorm, toMine ) < 0f;
		if ( normalMove > 0.5f && receding )
			return false;

		return true;
	}

	private void Detonate( Vector3 pos, Vector3 normal )
	{
		if ( _detonated )
			return;

		_detonated = true;
		ApplySplashDamage( pos );
		SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.CombatDanger, pos, OwnerObject.IsValid() ? OwnerObject : GameObject, 4.0f, GameObject, 2.0f, Sandbox.Npcs.StimulusKinds.Gunshot );
		BroadcastExplosion( pos, normal );
		GameObject.Destroy();
	}

	private void ApplySplashDamage( Vector3 origin )
	{
		if ( SplashRadius <= 0f || Scene is null )
			return;

		float radius = MathF.Max( 16f, SplashRadius );
		float radiusSq = radius * radius;
		var attacker = OwnerObject.IsValid() ? OwnerObject : GameObject;

		if ( SplashDamage > 0f )
		{
			foreach ( var target in Scene.GetAllComponents<Component.IDamageable>().ToArray() )
			{
				if ( target is not Component comp || !comp.IsValid() || comp.GameObject == GameObject )
					continue;

				float dist = comp.WorldPosition.Distance( origin );
				if ( dist > radius )
					continue;

				float falloff = 1f - (dist / radius);
				float dealt = SplashDamage * falloff;
				if ( dealt <= 0.5f )
					continue;

				var info = new DamageInfo( dealt, attacker, GameObject )
				{
					Position = comp.WorldPosition
				};
				info.Tags.Add( "blast" );
				info.Tags.Add( "aoe" );
				target.OnDamage( info );
			}
		}

		if ( SplashForce <= 0f )
			return;

		foreach ( var pc in Scene.GetAllComponents<PlayerController>().ToArray() )
		{
			if ( !pc.IsValid() || !pc.Body.IsValid() )
				continue;

			var delta = pc.WorldPosition + Vector3.Up * 32f - origin;
			float dist = delta.Length;
			if ( dist > radius || dist < 1e-2f )
				continue;

			float falloff = 1f - (dist / radius);
			pc.Body.Velocity += (delta / dist + Vector3.Up * 0.35f).Normal * (SplashForce * falloff);
		}

		foreach ( var rb in Scene.GetAllComponents<Rigidbody>().ToArray() )
		{
			if ( !rb.IsValid() || !rb.MotionEnabled || rb.GameObject == GameObject )
				continue;

			var delta = rb.WorldPosition - origin;
			float distSq = delta.LengthSquared;
			if ( distSq > radiusSq || distSq < 1e-4f )
				continue;

			float dist = MathF.Sqrt( distSq );
			float falloff = 1f - (dist / radius);
			rb.Velocity += (delta / dist + Vector3.Up * 0.35f).Normal * (SplashForce * falloff);
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastSound( string soundUrl, Vector3 pos, float volume )
	{
		if ( Application.IsDedicatedServer || string.IsNullOrWhiteSpace( soundUrl ) )
			return;

		SithMount.PlaySoundAtPosition( soundUrl, pos, volume );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void BroadcastExplosion( Vector3 pos, Vector3 normal )
	{
		if ( Application.IsDedicatedServer || Scene is null )
			return;

		var mount = Sandbox.Mounting.Directory.Get( "jkdf2" ) as SithMount;
		SithSpriteEffect.Spawn(
			Scene,
			mount,
			ImpactSpriteName,
			pos,
			normal,
			ImpactLifetime,
			ExplosionColor,
			ImpactLightRadius,
			ImpactBlastTime );

		if ( !string.IsNullOrWhiteSpace( ExplosionSoundUrl ) )
			SithMount.PlaySoundAtPosition( ExplosionSoundUrl, pos );
	}

	internal static void UpdateInHandVisibility( SithWeapon weapon, float deployTime, TimeUntil throwVisualGrace, ref bool wasEmpty )
	{
		if ( !weapon.IsValid() || !weapon.IsHeld || weapon.IsProxy )
			return;

		bool hasAmmo = weapon.HasPrimaryAmmo();
		bool show = hasAmmo || throwVisualGrace > 0f;

		if ( !show )
			wasEmpty = true;

		if ( weapon.ViewModel.IsValid() && weapon.ViewModel.GetComponent<SithWeaponViewModel>() is { IsValid: true } vm )
		{
			vm.Hidden = !show;
		}

		if ( weapon.WorldModel.IsValid() && weapon.WorldModel.GetComponent<SkinnedModelRenderer>() is { IsValid: true } wmRenderer )
		{
			wmRenderer.Enabled = show;
		}

		if ( wasEmpty && hasAmmo )
		{
			wasEmpty = false;
			if ( weapon.ViewModel.IsValid() && weapon.ViewModel.GetComponent<SithWeaponViewModel>() is { IsValid: true } restoredVm )
				restoredVm.Hidden = false;
			weapon.SetNextFire( deployTime );
			weapon.WeaponModel?.OnDeploy();
		}
	}

	internal static Rotation AlignUpToNormal( Vector3 normal )
	{
		var up = normal.LengthSquared > 1e-6f ? normal.Normal : Vector3.Up;
		var refFwd = MathF.Abs( up.z ) < 0.95f ? Vector3.Up : Vector3.Forward;
		var right = Vector3.Cross( refFwd, up ).Normal;
		var fwd = Vector3.Cross( up, right ).Normal;
		return Rotation.LookAt( fwd, up );
	}
}

using System;

namespace SithEngine;

[Title( "Sith Blaster Bolt" )]
[Category( "Sith Engine" )]
[Icon( "bolt" )]
[Library( "sith_projectile" )]
public sealed class SithProjectile : Component
{
	[Property] public Vector3 Velocity { get; set; }
	[Property] public float Damage { get; set; } = 12f;
	[Property] public float MinDamage { get; set; } = 0f;
	[Property] public float DamageDecayRate { get; set; } = 0f;
	[Property] public float SplashDamage { get; set; } = 0f;
	[Property] public float SplashRadius { get; set; } = 0f;
	[Property] public float SplashForce { get; set; } = 0f;
	[Property] public bool StickyOnHit { get; set; } = false;
	[Property] public float StuckFuseSeconds { get; set; } = 0f;
	[Property] public bool ExplodeOnFleshHit { get; set; } = false;
	[Property] public bool DetonateOnExpire { get; set; } = false;
	[Property] public bool DeflectableByMagSeal { get; set; } = false;
	[Property] public int MaxMagSealBounces { get; set; } = 5;
	[Property] public int MaxRicochets { get; set; } = 0;
	[Property] public float SpinDegreesPerSecond { get; set; } = 0f;
	[Property] public Color BoltColor { get; set; } = new Color( 1f, 0.15f, 0.1f );
	[Property] public string ProjectileModelUrl { get; set; }
	[Property] public string ProjectileAnimationName { get; set; }
	[Property] public string HitSoundUrl { get; set; }
	[Property] public string FleshHitSoundUrl { get; set; }
	[Property] public string RicochetSoundUrl { get; set; }
	[Property] public string FlightSoundUrl { get; set; }
	[Property] public string AttachSoundUrl { get; set; }
	[Property] public string ExplosionSoundUrl { get; set; }
	[Property] public string ImpactSpriteName { get; set; } = "bryx.spr";
	[Property] public float ImpactLifetime { get; set; } = 0.5f;
	[Property] public float ImpactBlastTime { get; set; } = 0.3f;
	[Property] public float ImpactLightRadius { get; set; } = 80f;
	[Property] public float LightRadius { get; set; } = 96f;
	[Property] public float VisualScale { get; set; } = 1f;
	[Property] public float SmokeTrailInterval { get; set; } = 0f;
	[Property] public string SmokeMaterialUrl { get; set; }
	[Property] public Color SmokeTint { get; set; } = Color.White;
	[Property] public GameObject OwnerObject { get; set; }
	[Property] public float Lifetime { get; set; } = 3f;

	private static Model _boltModel;
	private TimeSince _age;
	private TimeSince _sinceSmoke;
	private bool _impacted;
	private bool _stuck;
	private float _stuckFuseRemaining;
	private int _ricochetCount;
	private SoundFile _flightSound;
	private SoundHandle _flightSoundHandle;
	private GameObject _smokeTrailGo;
	private ParticleEffect _smokeTrailEffect;

	/// <summary>Reflects this bolt back from a blocking Dark Jedi NPC.</summary>
	public void ReflectFromNpc( GameObject newOwner, Vector3 newDirection )
	{
		if ( _impacted || SplashRadius > 0f )
			return;

		var dir = newDirection.LengthSquared > 1e-4f ? newDirection.Normal : -Velocity.Normal;
		float speed = MathF.Max( 400f, Velocity.Length );
		Velocity = dir * speed;
		WorldPosition += dir * 10f;
		WorldRotation = Rotation.LookAt( dir, Vector3.Up );
		OwnerObject = newOwner;
	}

	protected override void OnStart()
	{
		_age = 0f;
		_sinceSmoke = 0f;

		var mr = GameObject.AddComponent<SkinnedModelRenderer>();
		mr.UseAnimGraph = false;
		Model loadedModel = null;
		if ( !string.IsNullOrWhiteSpace( ProjectileModelUrl ) )
			loadedModel = Model.Load( ProjectileModelUrl );

		if ( loadedModel is not null && !loadedModel.IsError )
		{
			mr.Model = loadedModel;
			mr.Tint = Color.White;
			if ( VisualScale != 1f )
				GameObject.LocalScale = new Vector3( VisualScale );

			if ( !string.IsNullOrWhiteSpace( ProjectileAnimationName ) )
			{
				foreach ( var anim in loadedModel.AnimationNames )
				{
					if ( !anim.Equals( ProjectileAnimationName, StringComparison.OrdinalIgnoreCase ) )
						continue;

					mr.Sequence.Name = anim;
					mr.Sequence.Time = 0f;
					mr.Sequence.Looping = false;
					break;
				}
			}
		}
		else
		{
			mr.Model = GetOrBuildBoltModel();
			mr.Tint = BoltColor;
		}
		mr.RenderType = ModelRenderer.ShadowRenderType.Off;

		if ( LightRadius > 0f )
		{
			var light = GameObject.AddComponent<PointLight>();
			light.LightColor = BoltColor * 1.8f;
			light.Radius = LightRadius;
		}

		if ( !Application.IsDedicatedServer && !string.IsNullOrWhiteSpace( FlightSoundUrl ) )
		{
			_flightSound = SoundFile.Load( FlightSoundUrl );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( _impacted )
			return;

		if ( _stuck )
		{
			if ( StuckFuseSeconds > 0f )
			{
				_stuckFuseRemaining -= Time.Delta;
				if ( _stuckFuseRemaining <= 0f )
					Detonate( WorldPosition, WorldRotation.Forward, hitFlesh: false );
			}
			else if ( _age >= Lifetime )
			{
				if ( DetonateOnExpire )
					Detonate( WorldPosition, Vector3.Up, hitFlesh: false );
				else
					GameObject.Destroy();
			}
			return;
		}

		if ( _age >= Lifetime )
		{
			if ( DetonateOnExpire )
				Detonate( WorldPosition, Vector3.Up, hitFlesh: false );
			else
			{
				SithMount.StopSoundHandle( ref _flightSoundHandle );
				GameObject.Destroy();
			}
			return;
		}

		if ( !Application.IsDedicatedServer && _flightSound is not null )
			SithMount.MaintainLoopAtPosition( ref _flightSoundHandle, _flightSound, WorldPosition, 0.7f );

		if ( SpinDegreesPerSecond != 0f )
			WorldRotation *= Rotation.FromRoll( SpinDegreesPerSecond * Time.Delta );

		if ( SmokeTrailInterval > 0f && !Application.IsDedicatedServer && _sinceSmoke >= SmokeTrailInterval )
		{
			_sinceSmoke = 0f;
			SpawnSmokePuff( WorldPosition );
		}

		if ( DamageDecayRate > 0f && Damage > MinDamage )
			Damage = MathF.Max( MinDamage, Damage - DamageDecayRate * Time.Delta );

		var step = Velocity * Time.Delta;
		if ( step.LengthSquared <= 1e-6f )
			return;

		var from = WorldPosition;
		var to = from + step;
		var trace = Scene.Trace.Ray( from, to )
			.WithoutTags( "noclip" )
			.IgnoreGameObjectHierarchy( GameObject );

		if ( OwnerObject.IsValid() )
			trace = trace.IgnoreGameObjectHierarchy( OwnerObject );

		var hit = trace.Run();
		if ( hit.Hit )
		{
			bool hitFlesh = false;
			if ( hit.GameObject.IsValid() )
			{
				var hitPlayer = hit.GameObject.Components.GetInAncestorsOrSelf<PlayerController>();
				if ( SplashRadius <= 0f && hitPlayer.IsValid() )
				{
					var saber = hitPlayer.Components.GetInDescendantsOrSelf<SithLightsaber>();
					if ( saber.IsValid() && saber.CanDeflectProjectile( Velocity ) )
					{
						var aim = hitPlayer.EyeTransform;
						var spread = Rotation.From( Game.Random.Float( -3f, 3f ), Game.Random.Float( -3f, 3f ), 0f );
						var deflectDir = (aim.Rotation * spread).Forward;
						float speed = MathF.Max( 400f, Velocity.Length );
						Velocity = deflectDir * speed;
						WorldPosition = hit.EndPosition + deflectDir * 8f;
						WorldRotation = Rotation.LookAt( deflectDir, Vector3.Up );
						OwnerObject = hitPlayer.GameObject;
						saber.OnDeflectedProjectile( hit.EndPosition, hit.Normal.LengthSquared > 1e-4f ? hit.Normal : deflectDir );
						return;
					}
				}

				hitFlesh = hitPlayer.IsValid() ||
					hit.GameObject.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>().IsValid();
			}

			bool isMagSealed = !hitFlesh && DeflectableByMagSeal && IsMagSealedHit( hit );
			bool shouldBounce = !hitFlesh &&
				((isMagSealed && _ricochetCount < MaxMagSealBounces) ||
				 (MaxRicochets > 0 && _ricochetCount < MaxRicochets));

			if ( shouldBounce )
			{
				_ricochetCount++;
				var surfNormal = hit.Normal.LengthSquared > 1e-4f ? hit.Normal.Normal : -step.Normal;
				Velocity = Vector3.Reflect( Velocity, surfNormal );
				WorldPosition = hit.EndPosition + surfNormal * 1.5f;
				WorldRotation = Rotation.LookAt( Velocity.Normal, Vector3.Up );
				OwnerObject = null;

				if ( !Application.IsDedicatedServer )
				{
					var bounceUrl = !string.IsNullOrWhiteSpace( RicochetSoundUrl )
						? RicochetSoundUrl
						: (Sandbox.Mounting.Directory.Get( "jkdf2" ) as SithMount)?.FindSoundUrl( "ricochet01.wav" );
					if ( !string.IsNullOrWhiteSpace( bounceUrl ) )
						SithMount.PlaySoundAtPosition( bounceUrl, hit.EndPosition, 0.7f );
				}

				return;
			}

			if ( hit.GameObject.IsValid() && Damage > 0f )
			{
				foreach ( var target in hit.GameObject.Components.GetAll<Component.IDamageable>( FindMode.EverythingInSelfAndAncestors ) )
				{
					var info = new DamageInfo( Damage, OwnerObject, GameObject )
					{
						Position = hit.EndPosition
					};
					info.Tags.Add( SplashRadius > 0f ? "blast" : "bullet" );
					target.OnDamage( info );
				}
			}

			if ( StickyOnHit && !(hitFlesh && ExplodeOnFleshHit) )
			{
				_stuck = true;
				_stuckFuseRemaining = StuckFuseSeconds;
				DetachSmokeTrail();
				SithMount.StopSoundHandle( ref _flightSoundHandle );

				var normal = hit.Normal.LengthSquared > 1e-4f ? hit.Normal.Normal : -step.Normal;
				WorldPosition = hit.EndPosition + normal * 1.5f;
				WorldRotation = Rotation.LookAt( normal, Vector3.Up );

				if ( hit.GameObject.IsValid() && !hit.GameObject.IsDestroyed )
					GameObject.SetParent( hit.GameObject, true );

				if ( !Application.IsDedicatedServer )
					SithMount.PlaySoundAtPosition( AttachSoundUrl, hit.EndPosition, 0.8f );

				return;
			}

			Detonate( hit.EndPosition, hit.Normal, hitFlesh );
			return;
		}

		// JKDF2 bolts fly on through a water surface: +watersplash where they enter, and like every
		// physics thing their vertical speed is quartered on the way in (sithThing_EnterWater).
		if ( SithWaterVolume.TryFindCrossing( Scene, from, to, out var waterPoint, out bool enteringWater ) && enteringWater )
		{
			SithWaterVolume.SpawnSplash( Scene, waterPoint, actor: false );
			Velocity = Velocity.WithZ( Velocity.z * SithMoveModeSwim.EntryVerticalScale );
			if ( Velocity.LengthSquared > 1f && SpinDegreesPerSecond == 0f )
				WorldRotation = Rotation.LookAt( Velocity.Normal, Vector3.Up );
		}

		WorldPosition = to;
	}

	private static bool IsMagSealedHit( in SceneTraceResult hit )
	{
		if ( hit.GameObject.IsValid() &&
			(hit.GameObject.Tags.Has( "magsealed" ) || hit.GameObject.Tags.Has( "glass" ) || hit.GameObject.Tags.Has( "forcefield" )) )
			return true;

		if ( hit.Collider.IsValid() &&
			(hit.Collider.Tags.Has( "magsealed" ) || hit.Collider.Tags.Has( "glass" ) || hit.Collider.Tags.Has( "forcefield" )) )
			return true;

		var surfName = hit.Surface?.ResourceName;
		if ( !string.IsNullOrWhiteSpace( surfName ) &&
			(surfName.Contains( "glass", StringComparison.OrdinalIgnoreCase ) ||
			 surfName.Contains( "forcefield", StringComparison.OrdinalIgnoreCase ) ||
			 surfName.Contains( "magseal", StringComparison.OrdinalIgnoreCase )) )
			return true;

		return false;
	}

	private void Detonate( Vector3 pos, Vector3 normal, bool hitFlesh )
	{
		if ( _impacted )
			return;

		_impacted = true;
		SithMount.StopSoundHandle( ref _flightSoundHandle );

		if ( SplashDamage > 0f && SplashRadius > 0f )
		{
			DealRadialSplash( pos );
			SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.CombatDanger, pos, OwnerObject.IsValid() ? OwnerObject : GameObject, 3.5f, GameObject, 1.5f, Sandbox.Npcs.StimulusKinds.Gunshot );
		}
		else
		{
			SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.Noise, pos, OwnerObject.IsValid() ? OwnerObject : GameObject, 1.4f, GameObject, 0.9f );
		}

		if ( !Application.IsDedicatedServer )
		{
			string sfx = !string.IsNullOrWhiteSpace( ExplosionSoundUrl )
				? ExplosionSoundUrl
				: (hitFlesh && !string.IsNullOrWhiteSpace( FleshHitSoundUrl ) ? FleshHitSoundUrl : HitSoundUrl);

			SithMount.PlaySoundAtPosition( sfx, pos, SplashRadius > 0f ? 1f : 0.7f );

			if ( !string.IsNullOrWhiteSpace( ImpactSpriteName ) &&
				Sandbox.Mounting.Directory.Get( "jkdf2" ) is SithMount mount )
			{
				SithSpriteEffect.Spawn( Scene, mount, ImpactSpriteName, pos, normal, ImpactLifetime, BoltColor, ImpactLightRadius, ImpactBlastTime );
			}
		}

		GameObject.Destroy();
	}

	private void DealRadialSplash( Vector3 origin )
	{
		float radius = MathF.Max( 16f, SplashRadius );
		float radiusSq = radius * radius;
		var attacker = OwnerObject.IsValid() ? OwnerObject : GameObject;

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

	private void SpawnSmokePuff( Vector3 pos )
	{
		if ( Scene is null || Application.IsDedicatedServer )
			return;

		if ( !_smokeTrailEffect.IsValid() )
		{
			var sprite = SithParticleAssets.GetOrCreateSquareSprite();
			if ( sprite is null )
				return;

			_smokeTrailGo = new GameObject( true, "SithSmokeTrail" )
			{
				WorldPosition = pos,
				NetworkMode = NetworkMode.Never
			};
			_smokeTrailGo.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;

			_smokeTrailEffect = _smokeTrailGo.AddComponent<ParticleEffect>();
			_smokeTrailEffect.MaxParticles = 256;
			_smokeTrailEffect.ApplyShape = false;
			_smokeTrailEffect.ApplyColor = false;
			_smokeTrailEffect.ApplyAlpha = false;
			_smokeTrailEffect.ApplyRotation = false;
			_smokeTrailEffect.Force = true;
			_smokeTrailEffect.ForceDirection = new Vector3( 0f, 0f, 12f );
			_smokeTrailEffect.Damping = 0.6f;

			var renderer = _smokeTrailGo.AddComponent<ParticleSpriteRenderer>();
			renderer.Sprite = sprite;
			renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
			renderer.Lighting = false;
			renderer.Shadows = false;
			renderer.Opaque = false;
			renderer.Additive = false;
			renderer.Scale = 1f;
			renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.LookAtCamera;
		}

		// Retail +smoke (00_smoketrail.cog @ 0.05s): 8 square dots, range=0.03 JKU (12u),
		// elementsize=0.005 JKU (2u), vel=(0,0,0.12 JKU/s = 48 u/s), angvel=90 deg/s, timer=0.8s.
		const float range = 12f;
		const float dotSize = 2.0f;
		var colors = SithParticleAssets.GSmokeColors;
		var tint = SmokeTint;

		for ( int i = 0; i < 8; i++ )
		{
			var offset = Vector3.Random.Normal * Game.Random.Float( 1.5f, range );
			var swirl = Vector3.Cross( Vector3.Up, offset ).Normal * Game.Random.Float( 6f, 18f );
			var p = _smokeTrailEffect.Emit( pos + offset, 0f );
			p.Velocity = Vector3.Up * Game.Random.Float( 38f, 56f ) + swirl + Vector3.Random * 4f;
			p.Size = new Vector3( dotSize );
			var baseCol = colors[Game.Random.Int( 0, colors.Length - 1 )];
			p.Color = new Color( baseCol.r * tint.r, baseCol.g * tint.g, baseCol.b * tint.b );
			p.Alpha = 0.9f;
			p.DeathTime = p.BornTime + Game.Random.Float( 0.55f, 0.90f );
		}
	}

	private void DetachSmokeTrail()
	{
		if ( !_smokeTrailGo.IsValid() )
			return;

		var cleanup = _smokeTrailGo.AddComponent<SithDetachedTrailCleanup>();
		cleanup.Lifetime = 1.2f;
		_smokeTrailGo = null;
		_smokeTrailEffect = null;
	}

	protected override void OnDestroy()
	{
		DetachSmokeTrail();
		SithMount.StopSoundHandle( ref _flightSoundHandle );
		base.OnDestroy();
	}

	private static Model GetOrBuildBoltModel()
	{
		if ( _boltModel is not null && !_boltModel.IsError )
			return _boltModel;

		const float len = 14f;
		const float rad = 1.6f;
		Vector3 p0 = new( -len, 0f, 0f );
		Vector3 p1 = new( len, 0f, 0f );
		Vector3[] ring =
		[
			new( 0f, rad, 0f ),
			new( 0f, 0f, rad ),
			new( 0f, -rad, 0f ),
			new( 0f, 0f, -rad ),
		];

		var verts = new List<Vertex>( 16 );
		var indices = new List<int>( 24 );
		for ( int i = 0; i < 4; i++ )
		{
			var a = ring[i];
			var b = ring[(i + 1) % 4];
			AddTri( verts, indices, p0, a, b );
			AddTri( verts, indices, p1, b, a );
		}

		var mesh = new Mesh( Material.Load( "materials/default.vmat" ) );
		mesh.Bounds = new BBox( new Vector3( -len, -rad, -rad ), new Vector3( len, rad, rad ) );
		mesh.CreateVertexBuffer( verts.Count, verts );
		mesh.CreateIndexBuffer( indices.Count, indices );
		return _boltModel = Model.Builder.AddMesh( mesh ).Create();
	}

	private static void AddTri( List<Vertex> verts, List<int> indices, Vector3 a, Vector3 b, Vector3 c )
	{
		var n = Vector3.Cross( b - a, c - a ).Normal;
		var t = (b - a).Normal;
		int baseIdx = verts.Count;
		verts.Add( new Vertex( a, n, t, Vector4.Zero ) { Color = Color32.White } );
		verts.Add( new Vertex( b, n, t, Vector4.Zero ) { Color = Color32.White } );
		verts.Add( new Vertex( c, n, t, Vector4.Zero ) { Color = Color32.White } );
		indices.Add( baseIdx );
		indices.Add( baseIdx + 1 );
		indices.Add( baseIdx + 2 );
	}
}

[Hide]
public sealed class SithSmokePuff : Component
{
	[Property] public string MaterialUrl { get; set; }
	[Property] public float Lifetime { get; set; } = 0.8f;
	[Property] public Color Tint { get; set; } = Color.White;

	private static Model _quadModel;
	private float _age;
	private ModelRenderer _renderer;

	protected override void OnStart()
	{
		_age = 0f;
		if ( string.IsNullOrWhiteSpace( MaterialUrl ) || Material.Load( MaterialUrl ) is not { } srcMat )
		{
			GameObject.Destroy();
			return;
		}

		var mat = srcMat.CreateCopy();
		mat.SetFeature( "F_TRANSLUCENT", 1 );
		mat.Attributes.Set( "translucent", 1 );
		mat.Set( "g_flOpacityScale", 0.65f );

		_renderer = GameObject.AddComponent<ModelRenderer>();
		_renderer.Model = GetOrBuildQuadModel();
		_renderer.MaterialOverride = mat;
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		LocalScale = new Vector3( 0.45f );
	}

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		float t = Math.Clamp( _age / MathF.Max( 0.05f, Lifetime ), 0f, 1f );

		WorldPosition += Vector3.Up * (48f * Time.Delta);
		LocalScale = new Vector3( float.Lerp( 0.45f, 1.05f, t ) );

		if ( _renderer.IsValid() )
			_renderer.Tint = Tint.WithAlpha( Tint.a * (1f - t) );

		if ( Scene.Camera is { IsValid: true } cam )
		{
			var toCam = cam.WorldPosition - WorldPosition;
			if ( toCam.LengthSquared > 1e-4f )
				WorldRotation = Rotation.LookAt( toCam.Normal, Vector3.Up );
		}

		if ( _age >= Lifetime )
			GameObject.Destroy();
	}

	private static Model GetOrBuildQuadModel()
	{
		if ( _quadModel is not null && !_quadModel.IsError )
			return _quadModel;

		const float half = 8f;
		var n = Vector3.Forward;
		var tan = Vector3.Right;
		Vertex[] verts =
		[
			new( new Vector3( 0f, -half, -half ), n, tan, new Vector4( 0f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, half, -half ), n, tan, new Vector4( 1f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, half, half ), n, tan, new Vector4( 1f, 0f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, -half, half ), n, tan, new Vector4( 0f, 0f, 0f, 0f ) ) { Color = Color32.White },
		];
		int[] indices = [0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2];

		var mesh = new Mesh( Material.Load( "materials/default.vmat" ) );
		mesh.Bounds = new BBox( new Vector3( -2f, -half, -half ), new Vector3( 2f, half, half ) );
		mesh.CreateVertexBuffer( verts.Length, verts );
		mesh.CreateIndexBuffer( indices.Length, indices );
		return _quadModel = Model.Builder.AddMesh( mesh ).Create();
	}
}

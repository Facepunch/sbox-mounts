namespace Source1.Hl2;

/// <summary>Receives the game's NPC death event, including the corpse created by the victim.</summary>
public sealed class CombineBallDeaths( Scene scene ) : GameObjectSystem<CombineBallDeaths>( scene ), Component.IDamageable.IEvents
{
	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( !Networking.IsHost || !death.DamageInfo.Tags.Has( "combineball" ) ) return;
		var npc = death.Victim.GetComponent<Sandbox.Npcs.BaseNpc>();
		if ( !npc.IsValid() && !death.Victim.Tags.Has( "npc" ) ) return;

		if ( death.Ragdoll.IsValid() )
		{
			var effect = death.Ragdoll.AddComponent<CombineBallDissolve>();
			effect.Begin();
			death.Ragdoll.Network.Refresh( effect );
			return;
		}

		// NPCs with a custom death may leave no corpse. Copy only their visual for the fade.
		var source = npc?.Renderer ?? death.Victim.GetComponentInChildren<ModelRenderer>();
		if ( source?.Model is null ) return;
		var visual = new GameObject( false, "Dissolving NPC" ) { WorldTransform = source.WorldTransform };
		var renderer = visual.AddComponent<SkinnedModelRenderer>();
		renderer.CopyFrom( source );
		renderer.UseAnimGraph = false;
		visual.AddComponent<CombineBallDissolve>().Begin();
		visual.Enabled = true;
		visual.NetworkSpawn( true, null );
	}
}

/// <summary>The slow drift and fade of a ragdoll killed by a Combine ball.</summary>
public sealed class CombineBallDissolve : Component
{
	[Sync] TimeUntil End { get; set; }
	ModelPhysics _physics;
	ModelRenderer _model;
	readonly List<(BoneCollection.Bone Bone, BBox Bounds)> _boxes = new();
	readonly List<(ModelRenderer Renderer, Color Tint)> _renderers = new();
	GameObject _particles;
	ParticleEffect _sparks;
	ParticleEffect _longSparks;
	ParticleEffect _glow;

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		_model = GetComponentInChildren<ModelRenderer>();
		if ( _model?.Model is not {} model ) return;
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
			_renderers.Add( (renderer, renderer.Tint) );
		foreach ( var box in model.HitboxSet.All )
		{
			BBox? bounds = box.Shape switch
			{
				BBox b => b,
				Capsule c => c.Bounds,
				Sphere s => new BBox( s.Center - Vector3.One * s.Radius, s.Center + Vector3.One * s.Radius ),
				Cone c => c.Bounds,
				HitboxSet.Hull h when h.Points.Count > 0 => BBox.FromPoints( h.Points ),
				_ => null
			};
			if ( box.Bone is not null && bounds.HasValue ) _boxes.Add( (box.Bone, bounds.Value) );
		}
		_particles = new GameObject( Scene, false, "Combine ball dissolve particles" );
		_particles.NetworkMode = NetworkMode.Never;
		_particles.WorldPosition = WorldPosition;
		_sparks = Emitter( "effects/spark", new ParticleFloat( 0.4f, 0.5f ), 8, new ParticleFloat( 16, 64 ) );
		_longSparks = Emitter( "effects/spark", new ParticleFloat( 0.8f, 1 ), 4, new ParticleFloat( 16, 64 ) );
		_glow = Emitter( "effects/combinemuzzle2", 0.1f, 2, new ParticleFloat( -64, 128 ) );
		_particles.Enabled = true;
	}

	ParticleEffect Emitter( string material, ParticleFloat lifetime, float spin, ParticleFloat verticalSpeed )
	{
		var effect = Particles.Emitter( _particles, material, "hl2", true, false, 2048 );
		if ( !effect.IsValid() ) return null;
		effect.WorldPosition = WorldPosition;
		effect.Lifetime = lifetime;
		effect.InitialVelocity = new ParticleVector3 { X = new( -4, 4 ), Y = new( -4, 4 ), Z = verticalSpeed };
		effect.ApplyShape = effect.ApplyAlpha = effect.ApplyRotation = true;
		effect.Scale = effect.Alpha = WeaponEffects.LinearOverLife( 1, 0 );
		effect.InitialRoll = new ParticleFloat( 0, 360 );
		var degrees = spin * (180f / System.MathF.PI);
		effect.AngularVelocity = new ParticleVector3 { Z = new( -degrees, degrees ) };
		var sprite = effect.GetComponent<ParticleSpriteRenderer>( true );
		sprite.CameraFadeNear = 16;
		sprite.CameraFadeFar = 64;
		return effect;
	}

	internal void Begin() => End = 2;

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( End <= 0 )
		{
			GameObject.Destroy();
			return;
		}

		_physics ??= GetComponent<ModelPhysics>();
		if ( !_physics.IsValid() ) return;
		foreach ( var part in _physics.Bodies )
		{
			if ( part.Component is not {} body || !body.IsValid() ) continue;
			// The normal dissolve counters 102% of gravity and sheds up to 40 units/s per step.
			body.GravityScale = -0.02f;
			var velocity = body.Velocity;
			var speed = velocity.Length;
			if ( speed > 50 ) body.Velocity = velocity.Normal * System.MathF.Max( 50, speed - 40 );
		}
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		float remaining = End;
		var brightness = (remaining - 1).Clamp( 0, 1 );
		var opacity = (remaining * 10).Clamp( 0, 1 );
		foreach ( var (renderer, tint) in _renderers )
			if ( renderer.IsValid() ) renderer.Tint = (tint * brightness).WithAlpha( tint.a * opacity );

		var camera = Scene.Camera;
		if ( remaining <= 0 || Time.Delta <= 0 || !_model.IsValid() || !camera.IsValid() || !_model.SceneObject.IsValid() ) return;
		if ( !camera.GetFrustum().IsInside( _model.SceneObject.Bounds, partially: true ) ) return;
		var intensity = (2 - remaining).Clamp( 0, 1 );
		var glowCount = (int)(3 * intensity);
		var hasBox = false;
		if ( _model is SkinnedModelRenderer skinned )
		{
			foreach ( var (bone, bounds) in _boxes )
			{
				if ( !skinned.TryGetBoneTransform( bone, out var transform ) ) continue;
				EmitBox( bounds, transform, intensity, glowCount, camera );
				hasBox = true;
			}
		}
		if ( !hasBox ) EmitBox( _model.Model.Bounds, _model.WorldTransform, intensity, glowCount, camera );
	}

	void EmitBox( BBox bounds, Transform bone, float intensity, int glowCount, CameraComponent camera )
	{
		var center = bone.PointToWorld( bounds.Center );
		var view = bone.Rotation.Inverse * (camera.WorldPosition - center).Normal;
		var facing = view.Abs();
		var depth = facing.x > facing.y ? 0 : 1;
		if ( facing.z > facing[depth] ) depth = 2;
		var size = bounds.Size * bone.Scale.Abs();
		// Project the two most visible hitbox axes onto the view plane, including the box's depth.
		Vector3 Spread( int index )
		{
			var axis = index == 0 ? Vector3.Forward : index == 1 ? Vector3.Left : Vector3.Up;
			var projected = (axis - view * view[index]).Normal;
			var width = size[index] * System.MathF.Abs( projected[index] ) + size[depth] * System.MathF.Abs( projected[depth] );
			return bone.Rotation * projected * (0.375f * System.MathF.Max( 5, width ));
		}
		var x = Spread( (depth + 1) % 3 );
		var y = Spread( (depth + 2) % 3 );
		center += camera.WorldRotation.Forward * (-24 + 32 * intensity);
		Vector3 Position() => center + x * Game.Random.Float( -1, 1 ) + y * Game.Random.Float( -1, 1 );

		var sparks = glowCount == 0 ? _longSparks : _sparks;
		for ( var i = 0; i < 2 && sparks is { IsFull: false }; i++ )
		{
			if ( Game.Random.Int( 0, 2 ) != 0 ) continue;
			var p = sparks.Emit( Position(), 0 );
			p.Size = p.StartScale = glowCount == 0 ? 4 : 2 * (int)Game.Random.Float( 4, 6 );
		}
		for ( var i = 0; i < glowCount && _glow is { IsFull: false }; i++ )
		{
			var p = _glow.Emit( Position(), 0 );
			p.Size = p.StartScale = 2 * (int)Game.Random.Float( 8, 12 );
		}
	}

	protected override void OnDestroy()
	{
		// The last sparks keep drifting after the model disappears.
		if ( _particles.IsValid() && !Scene.IsDestroyed )
			_particles.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 0;
	}
}

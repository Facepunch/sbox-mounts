namespace Unity;

/// <summary>
/// A Unity particle system, simulated by its modules and drawn by <see cref="ParticleDrawer"/>. It keeps the system as
/// Unity stored it, as a scene can't hold its curves.
/// </summary>
[Title( "Unity Particle System" ), Category( "Unity" ), Icon( "grain" )]
public sealed partial class UnityParticleSystem : Component, Component.ExecuteInEditor
{
	/// <summary>The <c>ParticleSystem</c> record, base64.</summary>
	[Property, Hide] public string Data { get; set; }

	/// <summary>The particle material's look. A material made at runtime isn't found again when a scene is reopened, so it's made from these.</summary>
	[Property, Group( "Material" )] public Texture Texture { get; set; }
	/// <summary>Whether the texture was saved as data, which the game reads as it is rather than as a colour.</summary>
	[Property, Group( "Material" )] public bool TextureLinear { get; set; }
	[Property, Group( "Material" )] public Color Tint { get; set; } = Color.White;
	[Property, Group( "Material" )] public ParticleBlend Blend { get; set; }
	[Property, Group( "Material" )] public bool Fogged { get; set; } = true;
	/// <summary>How far behind a particle the scene has to be before it shows fully, in inches.</summary>
	[Property, Group( "Material" )] public float SoftDistance { get; set; }

	internal Material Material { get; private set; }
	/// <summary>Unity's render mode: 0 billboard, 1 stretched, 2 horizontal, 3 vertical, 4 mesh, 5 none.</summary>
	[Property, Group( "Renderer" )] public int RenderMode { get; set; }
	/// <summary>Unity's render alignment: 0 view, 1 world, 2 local, 3 facing, 4 velocity.</summary>
	[Property, Group( "Renderer" )] public int Alignment { get; set; }
	/// <summary>0 none, 1 by distance, 2 oldest in front, 3 youngest in front.</summary>
	[Property, Group( "Renderer" )] public int SortMode { get; set; }
	[Property, Group( "Renderer" )] public float LengthScale { get; set; } = 2;
	[Property, Group( "Renderer" )] public float VelocityScale { get; set; }
	/// <summary>The smallest and largest a particle may look, as shares of the view's height.</summary>
	[Property, Group( "Renderer" )] public float MinParticleSize { get; set; }
	[Property, Group( "Renderer" )] public float MaxParticleSize { get; set; } = 0.5f;
	[Property, Group( "Renderer" )] public Vector3 Pivot { get; set; }
	[Property, Group( "Renderer" )] public Vector3 Flip { get; set; }

	/// <summary>Whether it starts by itself, as Unity's play on awake does; off for effects the game's code starts.</summary>
	[Property] public bool PlayOnStart { get; set; } = true;

	/// <summary>
	/// The scale its scaling mode takes, along s&amp;box's axes: its whole hierarchy's (0 and 2) or only its own (1). Mode 2 only scales where
	/// particles are emitted from, the others all of the effect.
	/// </summary>
	[Property] public Vector3 Scale { get; set; } = Vector3.One;

	internal ParticleSystemData System { get; private set; }

	struct Particle
	{
		public Vector3 Position;       // in the simulation's space, inches; the system's own is before its scale
		public Vector3 Velocity;       // inches a second, without the velocity module's
		public Vector3 Rotation;       // radians, Unity's axes
		public Vector3 StartSize;      // inches, Unity's axes
		public Color StartColor;       // linear
		public float Age;
		public float Lifetime;
		public uint Seed;
	}

	Particle[] particles = [];
	int count;
	float time;             // since the system started, scaled by its speed
	float delay;
	float emitted;          // the rate's fractional particles carried between frames
	Vector3 lastEmitter;
	bool started;
	bool emitting = true;
	uint nextSeed = 1;
	ParticleDrawer drawer;

	bool WorldSpace => System.SimulationSpace == 1;

	/// <summary>The scale of particles' movement and size, by s&amp;box's axes.</summary>
	Vector3 ParticleScale => System.ScalingMode == 2 ? Vector3.One : Scale;
	/// <summary>The same, by Unity's axes, for sizes.</summary>
	Vector3 SizeScale
	{
		get
		{
			var s = ParticleScale;
			return new( MathF.Abs( s.y ), MathF.Abs( s.z ), MathF.Abs( s.x ) );
		}
	}

	protected override void OnEnabled()
	{
		if ( string.IsNullOrEmpty( Data ) ) return;
		try { System = ParticleSystemData.Read( ObjectReader.FromBytes( Convert.FromBase64String( Data ) ), GameObject.Name ); }
		catch ( Exception e ) { Log.Warning( $"{GameObject.Name}: {e.Message}" ); return; }
		particles = new Particle[Math.Clamp( System.MaxParticles, 1, 10000 )];
		count = 0;
		time = 0;
		emitted = 0;
		started = false;
		emitting = System.PlayOnAwake && PlayOnStart;
		nextSeed = (uint)GameObject.Id.GetHashCode() | 1;
		delay = System.StartDelay.Evaluate( 0, Random01( nextSeed, 99 ) );
		lastEmitter = WorldPosition;
		Material = MakeMaterial();
		if ( RenderMode is not (4 or 5) ) drawer = new ParticleDrawer( Scene.SceneWorld, this );
	}

	protected override void OnDisabled()
	{
		drawer?.Delete();
		drawer = null;
		System = null;
	}

	Material MakeMaterial()
	{
		var material = Material.Create( $"materials/unity/particles {Id}.vmat", "shaders/unity/particle.shader" );
		material.Set( "g_tColor", Texture ?? Sandbox.Texture.White );
		material.Set( "g_bColorLinear", Texture is not null && TextureLinear );
		var tint = Linear( Tint );
		material.Set( "g_vMainColor", new Vector4( tint.r, tint.g, tint.b, Tint.a ) );
		material.Set( "g_flSoftDistance", Blend is ParticleBlend.Opaque or ParticleBlend.Cutout ? 0f : SoftDistance );
		material.Set( "g_bFogged", Fogged );
		switch ( Blend )
		{
			case ParticleBlend.Additive: material.SetFeature( "F_ADDITIVE", 1 ); break;
			case ParticleBlend.Premultiplied: material.SetFeature( "F_PREMULTIPLIED", 1 ); break;
			case ParticleBlend.Cutout: material.SetFeature( "F_ALPHA_TEST", 1 ); break;
			case ParticleBlend.Opaque: break;
			default: material.SetFeature( "F_TRANSLUCENT", 1 ); break;
		}
		return material;
	}

	/// <summary>Starts emitting again, from the beginning of its duration.</summary>
	public void Play()
	{
		emitting = true;
		time = 0;
		emitted = 0;
	}

	public void Stop() => emitting = false;

	protected override void OnUpdate()
	{
		if ( System is null ) return;
		if ( !started )
		{
			started = true;
			// A prewarmed loop starts as if it had already run a whole cycle.
			if ( System.Prewarm && System.Looping && emitting )
				for ( float t = 0; t < System.Duration; t += 1f / 30 ) Step( 1f / 30 );
		}
		Step( Time.Delta );
		drawer?.Update();
	}

	void Step( float delta )
	{
		float dt = delta * System.SimulationSpeed;
		if ( dt <= 0 ) return;
		var rotation = WorldRotation;
		// Unity's gravity, in the simulation's space
		var gravity = new Vector3( 0, 0, -9.81f * Space.Scale );
		if ( !WorldSpace ) gravity = rotation.Inverse * gravity;
		float systemTime = Cycle( time );

		for ( int i = 0; i < count; i++ )
		{
			ref var p = ref particles[i];
			p.Age += dt;
			if ( p.Age >= p.Lifetime )
			{
				particles[i--] = particles[--count];
				continue;
			}
			Advance( ref p, dt, systemTime, gravity, rotation );
		}

		float before = time;
		time += dt;
		if ( emitting ) Emit( before, time );
		lastEmitter = WorldPosition;
	}

	/// <summary>Where in its duration the system is, from 0 to 1, for curves over the system's time.</summary>
	float Cycle( float t )
	{
		float duration = MathF.Max( System.Duration, 0.0001f );
		t -= delay;
		if ( t <= 0 ) return 0;
		return System.Looping ? t % duration / duration : MathF.Min( t / duration, 1 );
	}

	void Emit( float from, float to )
	{
		var emission = System.Emission;
		if ( !emission.Enabled ) return;
		float duration = MathF.Max( System.Duration, 0.0001f );
		float a = from - delay, b = to - delay;
		if ( b <= 0 ) return;
		if ( !System.Looping && a >= duration ) { emitting = false; return; }
		a = MathF.Max( a, 0 );
		if ( !System.Looping ) b = MathF.Min( b, duration );

		float phase = System.Looping ? b % duration / duration : b / duration;
		float rate = emission.RateOverTime.Evaluate( phase, Random01( nextSeed, 7 ) );
		float moved = (WorldPosition - lastEmitter).Length / Space.Scale;
		emitted += rate * (b - a) + emission.RateOverDistance.Evaluate( phase, Random01( nextSeed, 8 ) ) * moved;
		int n = (int)emitted;
		emitted -= n;
		for ( int i = 0; i < n; i++ ) Spawn( phase );

		foreach ( var burst in emission.Bursts )
		{
			int cycles = burst.Cycles <= 0 ? int.MaxValue : burst.Cycles;
			float interval = MathF.Max( burst.Interval, 0.0001f );
			// Bursts repeat within each loop of the duration.
			float loopStart = System.Looping ? MathF.Floor( a / duration ) * duration : 0;
			for ( float start = loopStart; start <= b; start += duration )
			{
				for ( int c = 0; c < cycles; c++ )
				{
					float at = start + burst.Time + c * interval;
					if ( at - start > duration || at > b ) break;
					if ( at < a || at == a && a > 0 ) continue;
					if ( burst.Probability < 1 && Random01( nextSeed++, 3 ) > burst.Probability ) continue;
					int burstCount = (int)MathF.Round( burst.Count.Evaluate( phase, Random01( nextSeed++, 4 ) ) );
					for ( int k = 0; k < burstCount; k++ ) Spawn( phase );
				}
				if ( !System.Looping ) break;
			}
		}
	}

	void Spawn( float phase )
	{
		if ( count >= particles.Length ) return;
		uint seed = nextSeed++;
		var s = System;
		var p = new Particle { Seed = seed };
		p.Lifetime = MathF.Max( s.StartLifetime.Evaluate( phase, Random01( seed, 0 ) ), 0.0001f );
		float speed = s.StartSpeed.Evaluate( phase, Random01( seed, 1 ) );
		float size = s.StartSize.Evaluate( phase, Random01( seed, 2 ) );
		p.StartSize = s.Size3D
			? new Vector3( size, s.StartSizeY.Evaluate( phase, Random01( seed, 10 ) ), s.StartSizeZ.Evaluate( phase, Random01( seed, 11 ) ) )
			: new Vector3( size );
		p.StartSize *= Space.Scale;
		var angle = s.Rotation3D
			? new Vector3( s.StartRotationX.Evaluate( phase, Random01( seed, 12 ) ), s.StartRotationY.Evaluate( phase, Random01( seed, 13 ) ), s.StartRotation.Evaluate( phase, Random01( seed, 5 ) ) )
			: new Vector3( 0, 0, s.StartRotation.Evaluate( phase, Random01( seed, 5 ) ) );
		if ( Random01( seed, 6 ) < s.RandomizeRotationDirection ) angle = -angle;
		p.Rotation = angle;
		p.StartColor = Linear( s.StartColor.Evaluate( phase, Random01( seed, 14 ) ) );

		var (position, direction) = Shapes.Emit( s.Shape, seed );
		// Unity's local space, metres, to the object's, inches
		var local = Space.Position( position );
		var velocity = Space.Direction( direction ) * speed * Space.Scale;
		// In its own space the system scales the movement as a whole; in the world's, only where particles start and how fast they set off.
		if ( WorldSpace )
		{
			p.Position = WorldTransform.PointToWorld( local * Scale );
			p.Velocity = WorldRotation * (velocity * ParticleScale);
		}
		else
		{
			p.Position = System.ScalingMode == 2 ? local * Scale : local;
			p.Velocity = velocity;
		}
		particles[count++] = p;
	}

	void Advance( ref Particle p, float dt, float systemTime, Vector3 gravity, Rotation rotation )
	{
		var s = System;
		float life = p.Age / p.Lifetime;
		uint seed = p.Seed;

		float gravityScale = s.GravityModifier.Evaluate( systemTime, Random01( seed, 20 ) );
		if ( gravityScale != 0 ) p.Velocity += gravity * gravityScale * dt;

		if ( s.ForceEnabled )
		{
			uint forceSeed = s.ForceRandomizePerFrame ? seed ^ (uint)(time * 997) : seed;
			var force = ModuleVector( s.ForceX, s.ForceY, s.ForceZ, life, forceSeed, 21 );
			p.Velocity += InSimulationSpace( force, s.ForceInWorldSpace, rotation ) * dt;
		}

		if ( s.LimitVelocityEnabled )
		{
			float limit = s.LimitVelocity.Evaluate( life, Random01( seed, 24 ) ) * Space.Scale;
			float speed = p.Velocity.Length;
			if ( speed > limit && speed > 0 )
			{
				// Dampen is the share of the excess taken off each frame, at Unity's reference 30 frames a second.
				float keep = MathF.Pow( 1 - Math.Clamp( s.LimitVelocityDampen, 0, 1 ), dt * 30 );
				p.Velocity *= float.Lerp( limit / speed, 1, keep );
			}
			float drag = s.Drag.Evaluate( life, Random01( seed, 25 ) );
			if ( drag > 0 ) p.Velocity *= MathF.Max( 0, 1 - drag * dt );
		}

		var velocity = p.Velocity;
		var module = s.Velocity;
		if ( module.Enabled )
		{
			velocity += InSimulationSpace( ModuleVector( module.X, module.Y, module.Z, life, seed, 26 ), module.InWorldSpace, rotation );
			velocity *= module.SpeedModifier.Evaluate( life, Random01( seed, 29 ) );
		}
		if ( s.Noise.Enabled ) velocity += InSimulationSpace( Noise.Velocity( s.Noise, p.Position / Space.Scale, time, life, seed ), false, rotation );
		p.Position += velocity * dt;

		if ( s.RotationEnabled )
		{
			float spin = s.RotationOverLifetime.Evaluate( life, Random01( seed, 30 ) );
			if ( s.RotationSeparateAxes )
				p.Rotation += new Vector3( s.RotationOverLifetimeX.Evaluate( life, Random01( seed, 31 ) ), s.RotationOverLifetimeY.Evaluate( life, Random01( seed, 32 ) ), spin ) * dt;
			else
				p.Rotation.z += spin * dt;
		}
	}

	/// <summary>A module's per-axis vector, in Unity's axes and metres, turned into s&amp;box's and inches.</summary>
	static Vector3 ModuleVector( MinMaxCurve x, MinMaxCurve y, MinMaxCurve z, float life, uint seed, int salt ) =>
		Space.Direction( new Vector3( x.Evaluate( life, Random01( seed, salt ) ), y.Evaluate( life, Random01( seed, salt + 1 ) ), z.Evaluate( life, Random01( seed, salt + 2 ) ) ) ) * Space.Scale;

	/// <summary>A vector in the world's axes or the system's own, in the axes particles are simulated in.</summary>
	Vector3 InSimulationSpace( Vector3 v, bool world, Rotation rotation )
	{
		if ( world == WorldSpace ) return v;
		return world ? rotation.Inverse * v : rotation * v;
	}

	/// <summary>A particle's size, colour and sheet frame now, for drawing.</summary>
	internal (Vector3 Position, Vector3 Velocity, Vector3 Size, Vector3 Rotation, Color Color, float Frame, int Row) Sample( int index )
	{
		ref var p = ref particles[index];
		var s = System;
		float life = p.Age / p.Lifetime;
		uint seed = p.Seed;
		var size = p.StartSize;
		if ( s.SizeEnabled )
		{
			float scale = s.SizeOverLifetime.Evaluate( life, Random01( seed, 40 ) );
			size = s.SizeSeparateAxes
				? size * new Vector3( scale, s.SizeOverLifetimeY.Evaluate( life, Random01( seed, 41 ) ), s.SizeOverLifetimeZ.Evaluate( life, Random01( seed, 42 ) ) )
				: size * scale;
		}
		var color = p.StartColor;
		if ( s.ColorEnabled ) color *= Linear( s.ColorOverLifetime.Evaluate( life, Random01( seed, 43 ) ) );

		float frame = 0;
		int row = 0;
		var uv = s.UV;
		if ( uv.Enabled && uv.Mode == 0 )
		{
			float start = uv.StartFrame.Evaluate( life, Random01( seed, 44 ) );
			float over = uv.TimeMode == 2 ? p.Age * uv.Fps : uv.FrameOverTime.Evaluate( life, Random01( seed, 45 ) );
			int frames = Math.Max( 1, uv.AnimationType == 1 ? uv.TilesX : uv.TilesX * uv.TilesY );
			float f = uv.TimeMode == 2 ? (start + over) / frames : start / frames + over * uv.Cycles;
			frame = (f - MathF.Floor( f )) * frames;
			if ( uv.AnimationType == 1 )
				row = uv.RowMode == 1 ? (int)(Random01( seed, 46 ) * uv.TilesY) : uv.RowIndex;
		}

		var position = WorldSpace ? p.Position : WorldTransform.PointToWorld( p.Position * ParticleScale );
		var velocity = WorldSpace ? p.Velocity : WorldRotation * (p.Velocity * ParticleScale);
		return (position, velocity, size * SizeScale, p.Rotation, color, frame, row);
	}

	internal int Count => count;
	internal float Age( int index ) => particles[index].Age;

	/// <summary>Unity's colours are as picked, in gamma; the high definition pipeline lights in linear.</summary>
	static Color Linear( Color c )
	{
		static float L( float v ) => v <= 0.04045f ? v / 12.92f : MathF.Pow( (v + 0.055f) / 1.055f, 2.4f );
		return new Color( L( c.r ), L( c.g ), L( c.b ), c.a );
	}

	/// <summary>A random number from 0 to 1 for a particle and one of its properties, the same every time it's asked for.</summary>
	internal static float Random01( uint seed, int salt )
	{
		uint h = seed * 0x9E3779B1u ^ (uint)salt * 0x85EBCA77u;
		h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
		return (h & 0xFFFFFF) / 16777216f;
	}
}

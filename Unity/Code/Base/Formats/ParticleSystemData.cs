namespace Unity;

/// <summary>A <c>ParticleSystem</c>, laid out alike from 2022.3 to 6000.4. Modules not simulated are read for being on.</summary>
internal sealed class ParticleSystemData
{
	public float Duration { get; init; }
	public float SimulationSpeed { get; init; }
	public bool Looping { get; init; }
	public bool Prewarm { get; init; }
	public bool PlayOnAwake { get; init; }
	public MinMaxCurve StartDelay { get; init; }
	/// <summary>0 local, 1 world, 2 custom transform.</summary>
	public int SimulationSpace { get; init; }
	/// <summary>0 hierarchy, 1 local, 2 shape.</summary>
	public int ScalingMode { get; init; }

	// Main module
	public MinMaxCurve StartLifetime { get; init; }
	public MinMaxCurve StartSpeed { get; init; }
	public MinMaxGradient StartColor { get; init; }
	public MinMaxCurve StartSize { get; init; }
	public MinMaxCurve StartSizeY { get; init; }
	public MinMaxCurve StartSizeZ { get; init; }
	public MinMaxCurve StartRotationX { get; init; }
	public MinMaxCurve StartRotationY { get; init; }
	public MinMaxCurve StartRotation { get; init; }
	public float RandomizeRotationDirection { get; init; }
	public int MaxParticles { get; init; }
	public bool Size3D { get; init; }
	public bool Rotation3D { get; init; }
	public MinMaxCurve GravityModifier { get; init; }

	public ShapeModule Shape { get; init; }
	public EmissionModule Emission { get; init; }

	public bool SizeEnabled { get; init; }
	public MinMaxCurve SizeOverLifetime { get; init; }
	public MinMaxCurve SizeOverLifetimeY { get; init; }
	public MinMaxCurve SizeOverLifetimeZ { get; init; }
	public bool SizeSeparateAxes { get; init; }

	public bool RotationEnabled { get; init; }
	public MinMaxCurve RotationOverLifetimeX { get; init; }
	public MinMaxCurve RotationOverLifetimeY { get; init; }
	public MinMaxCurve RotationOverLifetime { get; init; }
	public bool RotationSeparateAxes { get; init; }

	public bool ColorEnabled { get; init; }
	public MinMaxGradient ColorOverLifetime { get; init; }

	public UVModule UV { get; init; }
	public VelocityModule Velocity { get; init; }

	public bool ForceEnabled { get; init; }
	public MinMaxCurve ForceX { get; init; }
	public MinMaxCurve ForceY { get; init; }
	public MinMaxCurve ForceZ { get; init; }
	public bool ForceInWorldSpace { get; init; }
	public bool ForceRandomizePerFrame { get; init; }

	public bool LimitVelocityEnabled { get; init; }
	public MinMaxCurve LimitVelocity { get; init; }
	public float LimitVelocityDampen { get; init; }
	public MinMaxCurve Drag { get; init; }

	public NoiseModule Noise { get; init; }

	/// <summary>Modules that are on but not simulated, by name, to report.</summary>
	public List<string> Unsupported { get; } = [];

	public sealed class ShapeModule
	{
		public bool Enabled { get; init; }
		/// <summary>
		/// Unity's ParticleSystemShapeType: 0 sphere, 2 hemisphere, 4 cone, 5 box, 6 mesh, 8 cone volume, 10 circle,
		/// 12 single-sided edge, 13 mesh renderer, 14 skinned mesh renderer, 15 box shell, 16 box edge, 17 donut,
		/// 18 rectangle, 19 sprite, 20 sprite renderer.
		/// </summary>
		public int Type { get; init; }
		public float Angle { get; init; }
		public float Length { get; init; }
		public Vector3 BoxThickness { get; init; }
		public float RadiusThickness { get; init; }
		public float DonutRadius { get; init; }
		public Vector3 Position { get; init; }
		public Vector3 Rotation { get; init; }
		public Vector3 Scale { get; init; }
		public ObjectRef Mesh { get; init; }
		public float RandomDirection { get; init; }
		public float SphericalDirection { get; init; }
		public float RandomPosition { get; init; }
		public float Radius { get; init; }
		/// <summary>In degrees.</summary>
		public float Arc { get; init; }
		public bool AlignToDirection { get; init; }
	}

	public sealed class EmissionModule
	{
		public readonly record struct Burst( float Time, MinMaxCurve Count, int Cycles, float Interval, float Probability );

		public bool Enabled { get; init; }
		public MinMaxCurve RateOverTime { get; init; }
		public MinMaxCurve RateOverDistance { get; init; }
		public Burst[] Bursts { get; init; } = [];
	}

	public sealed class UVModule
	{
		public bool Enabled { get; init; }
		/// <summary>0 grid, 1 sprites.</summary>
		public int Mode { get; init; }
		/// <summary>0 lifetime, 1 speed, 2 frames a second.</summary>
		public int TimeMode { get; init; }
		public float Fps { get; init; }
		public MinMaxCurve FrameOverTime { get; init; }
		public MinMaxCurve StartFrame { get; init; }
		public int TilesX { get; init; }
		public int TilesY { get; init; }
		/// <summary>0 whole sheet, 1 single row.</summary>
		public int AnimationType { get; init; }
		public int RowIndex { get; init; }
		public float Cycles { get; init; }
		/// <summary>0 custom row, 1 random row, 2 the mesh's index.</summary>
		public int RowMode { get; init; }
	}

	public sealed class VelocityModule
	{
		public bool Enabled { get; init; }
		public MinMaxCurve X { get; init; }
		public MinMaxCurve Y { get; init; }
		public MinMaxCurve Z { get; init; }
		public MinMaxCurve OrbitalX { get; init; }
		public MinMaxCurve OrbitalY { get; init; }
		public MinMaxCurve OrbitalZ { get; init; }
		public MinMaxCurve OffsetX { get; init; }
		public MinMaxCurve OffsetY { get; init; }
		public MinMaxCurve OffsetZ { get; init; }
		public MinMaxCurve Radial { get; init; }
		public MinMaxCurve SpeedModifier { get; init; }
		public bool InWorldSpace { get; init; }
	}

	public sealed class NoiseModule
	{
		public bool Enabled { get; init; }
		public MinMaxCurve Strength { get; init; }
		public MinMaxCurve StrengthY { get; init; }
		public MinMaxCurve StrengthZ { get; init; }
		public bool SeparateAxes { get; init; }
		public float Frequency { get; init; }
		public bool Damping { get; init; }
		public int Octaves { get; init; }
		public float OctaveMultiplier { get; init; }
		public float OctaveScale { get; init; }
		public MinMaxCurve ScrollSpeed { get; init; }
		public MinMaxCurve PositionAmount { get; init; }
		public MinMaxCurve RotationAmount { get; init; }
		public MinMaxCurve SizeAmount { get; init; }
	}

	public static ParticleSystemData Read( ObjectRef self ) => Read( self.Open(), self.Id.ToString() );

	public static ParticleSystemData Read( ObjectReader r, string name )
	{
		r.Skip( 12 ); // game object
		float duration = r.Single();
		float simulationSpeed = r.Single();
		r.Skip( 4 * 3 + 8 + 4 ); // stop action, culling, ring buffer mode and range, emitter velocity mode
		bool looping = r.Bool(), prewarm = r.Bool(), playOnAwake = r.Bool();
		r.Skip( 2 ); // unscaled time, auto random seed
		r.Align();
		var startDelay = MinMaxCurve.Read( r );
		int space = r.Int32();
		r.Align();
		r.Reference(); // custom simulation space
		int scalingMode = r.Int32();
		r.Skip( 4 ); // random seed

		// Main module
		r.Bool(); r.Align();
		var lifetime = MinMaxCurve.Read( r );
		var speed = MinMaxCurve.Read( r );
		var color = MinMaxGradient.Read( r );
		var size = MinMaxCurve.Read( r );
		var sizeY = MinMaxCurve.Read( r );
		var sizeZ = MinMaxCurve.Read( r );
		var rotationX = MinMaxCurve.Read( r );
		var rotationY = MinMaxCurve.Read( r );
		var rotation = MinMaxCurve.Read( r );
		float flip = r.Single();
		r.Skip( 4 ); // gravity source
		int maxParticles = r.Int32();
		r.Skip( 12 ); // custom emitter velocity
		bool size3D = r.Bool(), rotation3D = r.Bool();
		r.Align();
		var gravity = MinMaxCurve.Read( r );

		var shape = ReadShape( r );
		var emission = ReadEmission( r );

		bool sizeOn = r.Bool(); r.Align();
		var sizeCurve = MinMaxCurve.Read( r );
		var sizeCurveY = MinMaxCurve.Read( r );
		var sizeCurveZ = MinMaxCurve.Read( r );
		bool sizeSeparate = r.Bool(); r.Align();

		bool rotationOn = r.Bool(); r.Align();
		var rotationCurveX = MinMaxCurve.Read( r );
		var rotationCurveY = MinMaxCurve.Read( r );
		var rotationCurve = MinMaxCurve.Read( r );
		bool rotationSeparate = r.Bool(); r.Align();

		bool colorOn = r.Bool(); r.Align();
		var colorGradient = MinMaxGradient.Read( r );

		var uv = ReadUV( r );
		var velocity = ReadVelocity( r );

		var unsupported = new List<string>();
		void Skip( string name, Action read ) { bool on = r.Bool(); r.Align(); read(); if ( on ) unsupported.Add( name ); }

		Skip( "inherit velocity", () => { r.Skip( 4 ); MinMaxCurve.Read( r ); } );
		Skip( "lifetime by emitter speed", () => { MinMaxCurve.Read( r ); r.Skip( 8 ); } );

		bool forceOn = r.Bool(); r.Align();
		var forceX = MinMaxCurve.Read( r );
		var forceY = MinMaxCurve.Read( r );
		var forceZ = MinMaxCurve.Read( r );
		bool forceWorld = r.Bool(), forceRandom = r.Bool();
		r.Align();

		Skip( "external forces", () => { MinMaxCurve.Read( r ); r.Skip( 8 ); r.SkipArray( 12 ); r.Align(); } );

		bool limitOn = r.Bool(); r.Align();
		MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); // per axis
		var limit = MinMaxCurve.Read( r );
		bool limitSeparate = r.Bool();
		r.Skip( 3 ); // in world space, drag by size and by speed
		r.Align();
		float dampen = r.Single();
		var drag = MinMaxCurve.Read( r );
		if ( limitOn && limitSeparate ) unsupported.Add( "limit velocity per axis" );

		var noise = ReadNoise( r );

		Skip( "size by speed", () => { MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); r.Skip( 8 ); r.Bool(); r.Align(); } );
		Skip( "rotation by speed", () => { MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); r.Bool(); r.Align(); r.Skip( 8 ); } );
		Skip( "colour by speed", () => { MinMaxGradient.Read( r ); r.Skip( 8 ); } );
		Skip( "collision", () =>
		{
			r.Skip( 12 + 3 ); r.Align();
			r.SkipArray( 12 ); r.Align();
			MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); MinMaxCurve.Read( r );
			r.Skip( 12 + 4 + 4 + 4 + 4 + 3 ); r.Align();
		} );
		Skip( "trigger", () => { r.Skip( 20 + 4 ); r.SkipArray( 12 ); r.Align(); } );
		Skip( "sub emitters", () => { r.SkipArray( 12 + 12 ); r.Align(); } );
		Skip( "lights", () => { r.Skip( 4 ); r.Reference(); r.Skip( 4 ); r.Align(); MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); r.Skip( 4 ); } );
		Skip( "trails", () =>
		{
			r.Skip( 8 ); MinMaxCurve.Read( r );
			r.Skip( 4 + 4 + 8 + 4 + 4 + 8 ); r.Align();
			MinMaxGradient.Read( r ); MinMaxCurve.Read( r ); MinMaxGradient.Read( r );
		} );
		Skip( "custom data", () =>
		{
			for ( int i = 0; i < 2; i++ ) { r.Skip( 8 ); MinMaxGradient.Read( r ); for ( int j = 0; j < 4; j++ ) MinMaxCurve.Read( r ); }
		} );
		if ( r.Remaining != 0 ) throw new InvalidDataException( $"Particle system {name} has {r.Remaining} bytes left over." );

		var data = new ParticleSystemData
		{
			Duration = duration, SimulationSpeed = simulationSpeed, Looping = looping, Prewarm = prewarm, PlayOnAwake = playOnAwake,
			StartDelay = startDelay, SimulationSpace = space, ScalingMode = scalingMode,
			StartLifetime = lifetime, StartSpeed = speed, StartColor = color, StartSize = size, StartSizeY = sizeY, StartSizeZ = sizeZ,
			StartRotationX = rotationX, StartRotationY = rotationY, StartRotation = rotation, RandomizeRotationDirection = flip,
			MaxParticles = maxParticles, Size3D = size3D, Rotation3D = rotation3D, GravityModifier = gravity,
			Shape = shape, Emission = emission,
			SizeEnabled = sizeOn, SizeOverLifetime = sizeCurve, SizeOverLifetimeY = sizeCurveY, SizeOverLifetimeZ = sizeCurveZ, SizeSeparateAxes = sizeSeparate,
			RotationEnabled = rotationOn, RotationOverLifetimeX = rotationCurveX, RotationOverLifetimeY = rotationCurveY, RotationOverLifetime = rotationCurve, RotationSeparateAxes = rotationSeparate,
			ColorEnabled = colorOn, ColorOverLifetime = colorGradient,
			UV = uv, Velocity = velocity,
			ForceEnabled = forceOn, ForceX = forceX, ForceY = forceY, ForceZ = forceZ, ForceInWorldSpace = forceWorld, ForceRandomizePerFrame = forceRandom,
			LimitVelocityEnabled = limitOn, LimitVelocity = limit, LimitVelocityDampen = dampen, Drag = drag,
			Noise = noise
		};
		data.Unsupported.AddRange( unsupported );
		if ( space == 2 ) data.Unsupported.Add( "custom simulation space" );
		return data;
	}

	static ShapeModule ReadShape( ObjectReader r )
	{
		bool on = r.Bool(); r.Align();
		int type = r.Int32();
		float angle = r.Single(), length = r.Single();
		var boxThickness = r.Vector3();
		float radiusThickness = r.Single(), donutRadius = r.Single();
		var position = r.Vector3();
		var rotation = r.Vector3();
		var scale = r.Vector3();
		r.Skip( 4 + 4 + 4 ); // placement, mesh material index, normal offset
		r.Skip( 8 ); MinMaxCurve.Read( r ); // mesh spawn mode, spread, speed
		var mesh = r.Reference();
		r.Reference(); r.Reference(); r.Reference(); r.Reference(); // mesh renderer, skinned mesh renderer, sprite, sprite renderer
		r.Skip( 2 ); // use mesh material index, use mesh colours
		bool align = r.Bool();
		r.Align();
		r.Reference(); // texture
		r.Skip( 12 + 3 ); r.Align();
		float randomDirection = r.Single(), sphericalDirection = r.Single(), randomPosition = r.Single();
		float radius = r.Single();
		r.Skip( 8 ); MinMaxCurve.Read( r );
		float arc = r.Single();
		r.Skip( 8 ); MinMaxCurve.Read( r );
		return new ShapeModule
		{
			Enabled = on, Type = type, Angle = angle, Length = length, BoxThickness = boxThickness, RadiusThickness = radiusThickness,
			DonutRadius = donutRadius, Position = position, Rotation = rotation, Scale = scale, Mesh = mesh,
			RandomDirection = randomDirection, SphericalDirection = sphericalDirection, RandomPosition = randomPosition,
			Radius = radius, Arc = arc, AlignToDirection = align
		};
	}

	static EmissionModule ReadEmission( ObjectReader r )
	{
		bool on = r.Bool(); r.Align();
		var rate = MinMaxCurve.Read( r );
		var distance = MinMaxCurve.Read( r );
		r.Skip( 4 ); r.Align(); // burst count, repeated in the array
		var bursts = r.Array( () => new EmissionModule.Burst( r.Single(), MinMaxCurve.Read( r ), r.Int32(), r.Single(), r.Single() ) );
		r.Align();
		return new EmissionModule { Enabled = on, RateOverTime = rate, RateOverDistance = distance, Bursts = bursts };
	}

	static UVModule ReadUV( ObjectReader r )
	{
		bool on = r.Bool(); r.Align();
		int mode = r.Int32(), timeMode = r.Int32();
		float fps = r.Single();
		var frame = MinMaxCurve.Read( r );
		var start = MinMaxCurve.Read( r );
		r.Skip( 8 ); // speed range
		int tilesX = r.Int32(), tilesY = r.Int32(), animation = r.Int32(), row = r.Int32();
		float cycles = r.Single();
		r.Skip( 4 ); // uv channels
		int rowMode = r.Int32();
		r.SkipArray( 12 ); r.Align(); // sprites
		r.Skip( 8 ); // flip
		return new UVModule
		{
			Enabled = on, Mode = mode, TimeMode = timeMode, Fps = fps, FrameOverTime = frame, StartFrame = start,
			TilesX = tilesX, TilesY = tilesY, AnimationType = animation, RowIndex = row, Cycles = cycles, RowMode = rowMode
		};
	}

	static VelocityModule ReadVelocity( ObjectReader r )
	{
		bool on = r.Bool(); r.Align();
		var curves = new MinMaxCurve[11];
		for ( int i = 0; i < curves.Length; i++ ) curves[i] = MinMaxCurve.Read( r );
		bool world = r.Bool(); r.Align();
		return new VelocityModule
		{
			Enabled = on, X = curves[0], Y = curves[1], Z = curves[2], OrbitalX = curves[3], OrbitalY = curves[4], OrbitalZ = curves[5],
			OffsetX = curves[6], OffsetY = curves[7], OffsetZ = curves[8], Radial = curves[9], SpeedModifier = curves[10], InWorldSpace = world
		};
	}

	static NoiseModule ReadNoise( ObjectReader r )
	{
		bool on = r.Bool(); r.Align();
		var strength = MinMaxCurve.Read( r );
		var strengthY = MinMaxCurve.Read( r );
		var strengthZ = MinMaxCurve.Read( r );
		bool separate = r.Bool(); r.Align();
		float frequency = r.Single();
		bool damping = r.Bool(); r.Align();
		int octaves = r.Int32();
		float octaveMultiplier = r.Single(), octaveScale = r.Single();
		r.Skip( 4 ); // quality
		var scroll = MinMaxCurve.Read( r );
		MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); MinMaxCurve.Read( r ); // remap
		r.Bool(); r.Align(); // remap on
		var position = MinMaxCurve.Read( r );
		var rotation = MinMaxCurve.Read( r );
		var size = MinMaxCurve.Read( r );
		return new NoiseModule
		{
			Enabled = on, Strength = strength, StrengthY = strengthY, StrengthZ = strengthZ, SeparateAxes = separate, Frequency = frequency,
			Damping = damping, Octaves = octaves, OctaveMultiplier = octaveMultiplier, OctaveScale = octaveScale, ScrollSpeed = scroll,
			PositionAmount = position, RotationAmount = rotation, SizeAmount = size
		};
	}
}

/// <summary>A <c>ParticleSystemRenderer</c>: how its system's particles are drawn.</summary>
internal sealed class ParticleRendererData
{
	public bool IsEnabled { get; init; }
	public bool CastsShadows { get; init; }
	public ObjectRef[] Materials { get; init; } = [];
	public int SortingOrder { get; init; }
	/// <summary>0 billboard, 1 stretched, 2 horizontal, 3 vertical, 4 mesh, 5 none.</summary>
	public int RenderMode { get; init; }
	/// <summary>0 none, 1 by distance, 2 oldest first, 3 youngest first.</summary>
	public int SortMode { get; init; }
	/// <summary>The largest and smallest share of the screen's height a particle may take.</summary>
	public float MinParticleSize { get; init; }
	public float MaxParticleSize { get; init; }
	public float CameraVelocityScale { get; init; }
	public float VelocityScale { get; init; }
	public float LengthScale { get; init; }
	/// <summary>0 view, 1 world, 2 local, 3 facing, 4 velocity.</summary>
	public int Alignment { get; init; }
	public Vector3 Pivot { get; init; }
	public Vector3 Flip { get; init; }
	public ObjectRef Mesh { get; init; }

	public static ParticleRendererData Read( ObjectRef self )
	{
		var r = self.Open();
		r.Skip( 12 );
		bool enabled = r.Bool();
		bool shadows = r.Byte() != 0;
		r.Skip( self.File.Fields.RendererFlags( self.Class ) - 2 + 8 ); // flags, layer and priority
		r.Skip( 4 + 32 ); // lightmaps
		var materials = r.References();
		r.Skip( 4 ); // static batch
		r.Reference(); r.Reference(); r.Reference(); // batch root, probe anchor, probe volume override
		r.Skip( 4 + 2 );
		int order = r.Int16();
		r.Skip( 4 ); // mask interaction
		int mode = r.UInt16();
		r.Byte(); // mesh distribution
		int sort = r.Byte();
		float min = r.Single(), max = r.Single(), cameraVelocity = r.Single(), velocity = r.Single(), length = r.Single();
		r.Skip( 4 * 3 ); // sorting fudge, normal direction, shadow bias
		int alignment = r.Int32();
		var pivot = r.Vector3();
		var flip = r.Vector3();
		r.Skip( 5 ); r.Align(); // instancing, colour space, roll, freeform stretching, rotate with stretch
		r.Bool(); r.Align(); r.SkipArray( 1 ); r.Align(); // custom vertex streams
		if ( self.File.Fields.HasTrailVertexStreams ) { r.Bool(); r.Align(); r.SkipArray( 1 ); r.Align(); }
		var mesh = r.Reference();
		return new ParticleRendererData
		{
			IsEnabled = enabled, CastsShadows = shadows, Materials = materials, SortingOrder = order, RenderMode = mode, SortMode = sort,
			MinParticleSize = min, MaxParticleSize = max, CameraVelocityScale = cameraVelocity, VelocityScale = velocity, LengthScale = length,
			Alignment = alignment, Pivot = pivot, Flip = flip, Mesh = mesh
		};
	}
}

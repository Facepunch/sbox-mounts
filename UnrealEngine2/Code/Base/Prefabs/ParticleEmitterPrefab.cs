using Sandbox;
using Sandbox.Mounting;
using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

internal class ParticleEmitterPrefab( ParticleEmitterPrefab.Layer[] layers, float units, bool loop ) : ResourceLoader<GameMount>
{
	// UE2 sprite size is the distance from the center to the edge. The renderer expects the full width.
	internal const float SpriteScale = 2;
	public bool Overlay { get; init; }

	/// <param name="Modulated">The sheet was converted from a <c>PTDS_Modulated</c> texture (see <c>SheetTexture</c>), so it is alpha blended.</param>
	internal record struct Layer( UnrealParticleEmitter Emitter, string Sheet, string StripMaterial = null, bool Ring = false, float ForwardSpeed = 0, bool Modulated = false );

	public ParticleEmitterPrefab( UnrealParticleEmitter layer, string sheet, float units, bool loop = false, string stripMaterial = null )
		: this( [new( layer, sheet, stripMaterial )], units, loop ) { }

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var group = layers.Length > 1 ? new GameObject( true, Path ) { NetworkMode = NetworkMode.Never } : null;
			if ( group is not null && !loop ) group.AddComponent<TemporaryEffect>();
			for ( int i = 0; i < layers.Length; i++ )
			{
				var effect = AddLayer( group, layers[i] );
				if ( i == 0 ) ConfigurePrimaryEmitter( effect, layers[i].Emitter );
			}
		}
		return builder.Create();
	}

	ParticleEffect AddLayer( GameObject parent, Layer source )
	{
		var (layer, sheet, stripMaterial, ringShape, forwardSpeed, _) = source;
		var root = new GameObject( true, layer.Mesh ?? layer.Texture ) { NetworkMode = NetworkMode.Never, Parent = parent };
		var effect = root.AddComponent<ParticleEffect>();
		EmitterColor.Apply( effect, layer, layer.Life.y, sprite: layer.Mesh is null && stripMaterial is null );
		effect.Collision = layer.UseCollision;
		effect.MaxParticles = layer.Count;
		effect.Lifetime = new( layer.Life.x, layer.Life.y );
		effect.LocalSpace = layer.CoordinateSystem == 1 ? 1 : 0;
		effect.ApplyShape = true;
		float sizeUnits = layer.Mesh is null ? units : 1;
		effect.InitialScale = new( layer.Size.x * sizeUnits, layer.Size.y * sizeUnits );
		EmitterVelocity.Apply( effect, layer, units, forwardSpeed );
		effect.Force = layer.Acceleration != Vector3.Zero;
		effect.ForceDirection = layer.Acceleration * units;
		effect.ForceSpace = layer.CoordinateSystem == 1 ? ParticleEffect.SimulationSpace.Local : ParticleEffect.SimulationSpace.World;
		effect.Scale = SizeCurve( layer );
		ApplySheet( effect, layer );
		var origin = root;
		if ( layer.Location.Center != Vector3.Zero )
		{
			origin = new GameObject( root, true, "Emission origin" ) { LocalPosition = layer.Location.Center * units };
			if ( !loop ) root.AddComponent<TemporaryEffect>();
		}
		ParticleEmitter emitter;
		if ( ringShape )
		{
			var ring = origin.AddComponent<ParticleRingEmitter>();
			ring.Thickness = 0;
			emitter = ring;
		}
		else emitter = AddEmitter( origin, layer, units );
		emitter.Delay = new( layer.Delay.x, layer.Delay.y );
		float rate = layer.Rate > 0 ? layer.Rate : layer.Count / layer.Life.y;
		emitter.Rate = rate;
		emitter.Duration = layer.Count / rate;
		emitter.Burst = 0;
		emitter.Loop = loop;
		emitter.DestroyOnEnd = !loop;
		if ( layer.Mesh is not null )
		{
			var renderer = root.AddComponent<ParticleModelRenderer>();
			renderer.Choices = [Model.Load( $"mount://{Host.Ident}/models/{layer.Mesh}.vmdl" )];
			if ( layer.SpinParticles )
			{
				var start = layer.StartRotation;
				var spin = layer.RotationRate;
				// UE2 mesh emitters use Y for pitch, X for yaw and Z for roll.
				effect.InitialPitch = new( -start.Maxs.y * 360, -start.Mins.y * 360 );
				effect.InitialYaw = new( -start.Maxs.x * 360, -start.Mins.x * 360 );
				effect.InitialRoll = new( start.Mins.z * 360, start.Maxs.z * 360 );
				effect.ApplyRotation = true;
				effect.AngularVelocity = new()
				{
					X = SpinSpeed( -spin.Maxs.y, -spin.Mins.y, layer.ReverseSpinChance.y ),
					Y = SpinSpeed( -spin.Maxs.x, -spin.Mins.x, layer.ReverseSpinChance.x ),
					Z = SpinSpeed( spin.Mins.z, spin.Maxs.z, layer.ReverseSpinChance.z )
				};
			}
		}
		else if ( stripMaterial is not null && layer.BeamEndMode == 1 )
		{
			var beam = root.AddComponent<DistanceBeamRenderer>();
			beam.Material = Material.Load( $"mount://{Host.Ident}/{stripMaterial}" );
			beam.Effect = effect;
			beam.Distance = layer.BeamDistance * units;
			beam.Local = layer.CoordinateSystem == 1;
			beam.LowPoints = layer.LowPoints;
			beam.HighPoints = layer.HighPoints;
			beam.LowNoise = new BBox( layer.LowNoise.Mins * units, layer.LowNoise.Maxs * units );
			beam.HighNoise = new BBox( layer.HighNoise.Mins * units, layer.HighNoise.Maxs * units );
			beam.TextureU = layer.BeamTextureU;
		}
		else if ( stripMaterial is not null )
		{
			var strip = root.AddComponent<StripRenderer>();
			strip.Material = Material.Load( $"mount://{Host.Ident}/{stripMaterial}" );
			strip.Effect = effect;
		}
		else
		{
			if ( layer.SpinParticles )
			{
				effect.ApplyRotation = true;
				effect.InitialRoll = new( layer.Spin.x * 360, layer.Spin.y * 360 );
				effect.AngularVelocity = new() { Z = SpinSpeed( layer.SpinRate.x, layer.SpinRate.y, layer.ReverseSpinChance.x ) };
			}
			var renderer = root.AddComponent<ParticleSpriteRenderer>();
			renderer.RenderOptions.Game = !Overlay;
			renderer.RenderOptions.Overlay = Overlay;
			renderer.Scale = SpriteScale;
			renderer.Sprite = GameResource.Load<Sprite>( $"mount://{Host.Ident}/{sheet}" );
			renderer.Additive = layer.DrawStyle != 1 && !source.Modulated;
			renderer.Lighting = false;
			ApplyDirection( renderer, effect, layer );
		}
		return effect;
	}

	internal static void ApplyDirection( ParticleSpriteRenderer renderer, ParticleEffect effect, UnrealParticleEmitter layer )
	{
		if ( layer.DirectionMode is 1 or 2 )
		{
			// UE2 uses velocity as the sprite's up or right axis.
			renderer.FaceVelocity = true;
			renderer.RotationOffset = layer.DirectionMode == 2 ? 270 : 0;
		}
		else if ( layer.DirectionMode == 4 )
		{
			renderer.Alignment = ParticleSpriteRenderer.BillboardAlignment.Object;
			if ( layer.ProjectionNormal != Vector3.Zero )
			{
				var angles = Rotation.LookAt( layer.ProjectionNormal.Normal ).Angles();
				effect.ApplyRotation = true;
				effect.InitialPitch = angles.pitch;
				effect.InitialYaw = angles.yaw;
			}
		}
	}

	protected virtual void ConfigurePrimaryEmitter( ParticleEffect effect, UnrealParticleEmitter layer ) { }

	internal static ParticleEmitter AddEmitter( GameObject origin, UnrealParticleEmitter layer, float units )
	{
		if ( layer is not null && layer.LocationShape != 1 && layer.Location.Size != Vector3.Zero )
		{
			var box = origin.AddComponent<ParticleBoxEmitter>();
			box.Size = layer.Location.Size * units;
			return box;
		}
		var sphere = origin.AddComponent<ParticleSphereEmitter>();
		sphere.Radius = layer is { LocationShape: 1 } ? layer.SphereRadius.y * units : 0;
		if ( layer is { LocationShape: 1 } )
		{
			sphere.MinimumRadius = layer.SphereRadius.x * units;
			if ( layer.VelocityDirection == 3 )
				sphere.RadialVelocity = new( layer.RadialSpeed.x * units, layer.RadialSpeed.y * units );
		}
		sphere.Velocity = 0;
		return sphere;
	}

	internal static ParticleFloat SpinSpeed( float min, float max, float reverseChance )
	{
		min *= 360;
		max *= 360;
		if ( min == 0 && max == 0 ) return 0;
		if ( reverseChance <= 0 ) return new( min, max );
		if ( reverseChance >= 1 ) return new( -min, -max );
		if ( reverseChance == 0.5f && (min == 0 || max == 0) )
		{
			float limit = System.MathF.Max( -min, max );
			return new( -limit, limit );
		}

		// Split the particle's seed between the two directions, retaining the full speed range on each side.
		static Curve.Frame Key( float seed, float speed ) => new( seed, speed ) { Mode = Curve.HandleMode.Linear };
		return new()
		{
			Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Seed,
			CurveA = new Curve( Key( 0, -max ), Key( reverseChance, -min ), Key( reverseChance, min ), Key( 1, max ) )
		};
	}

	internal static ParticleFloat SizeCurve( UnrealParticleEmitter layer, Vector2? firstTwoSizes = null )
	{
		var keys = layer?.SizeScale;
		if ( keys is not { Length: > 0 } )
		{
			if ( firstTwoSizes is not { } sizes ) return 1;
			if ( sizes.x == sizes.y ) return sizes.x;
			keys = [new( 0, sizes.x ), new( 1, sizes.y )];
		}

		var curve = new Curve();
		for ( int i = 0; i < keys.Length; i++ )
		{
			var key = keys[i];
			if ( firstTwoSizes is { } sizes && i < 2 && sizes[i] != 0 ) key.y = sizes[i];
			curve.AddPoint( new Curve.Frame( key.x, key.y ) { Mode = Curve.HandleMode.Linear } );
		}
		if ( layer?.SizeScaleRepeats > 0 && curve.Length > 1 )
		{
			var frames = new System.Collections.Generic.List<Curve.Frame>();
			foreach ( var (time, source) in EmitterCurve.Repeat( curve.Frames, k => k.Time, layer.SizeScaleRepeats ) )
				frames.Add( new Curve.Frame( time, curve.Evaluate( source ) ) { Mode = Curve.HandleMode.Linear } );
			curve = new Curve( frames );
		}
		return new() { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Life, CurveA = curve };
	}

	internal static void ApplySheet( ParticleEffect effect, UnrealParticleEmitter layer )
	{
		if ( layer.Columns * layer.Rows <= 1 ) return;
		effect.SheetSequence = true;
		effect.SnapToFrame = layer.RandomSubdivision || !layer.BlendSubdivisions;
		effect.SequenceFitToLifetime = !layer.RandomSubdivision;
		effect.SequenceSpeed = layer.RandomSubdivision ? 0 : 1;
		effect.SequenceTime = layer.RandomSubdivision ? new ParticleFloat( 0, 1 ) : 0;
	}
}

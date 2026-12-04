namespace Diesel;

/// <summary>
/// Immutable billboard plan preserving Diesel's clocks and integrator order.
/// Particle workers need no scene access or XML parsing.
/// </summary>
sealed class EffectParticlePlan
{
	public string Texture { get; private init; }
	public Vector3 Uv { get; private init; }
	public Vector3 UvSize { get; private init; }
	public Vector3[] FrameOffsets { get; private init; } = [];
	public bool Additive { get; private init; }
	public float Lifetime { get; private init; }
	public float VelocityInheritance { get; private init; }
	Vector3 positionMin, positionMax, velocityMin, velocityMax, sizeMin, sizeMax, aspect;
	bool positionWorld, velocityWorld, aspectSize, ages;
	Range sizeRange, age, angle, spin, opacity, colorMultiplier;
	Vector3 colorMin, colorMax;
	bool colorGradient, hasCenterVelocity, centerInward;
	Vector3 center;
	Range centerSpeed;
	float centerJitter;
	Input sizeInput, colorInput, opacityInput, angleInput;
	bool visualParticleAge;
	bool randomFrame, loopFrames;
	float framesPerSecond;
	int initialFrameCount;
	Operation[] operations;

	static float N( XmlNode node, string key, float fallback = 0 ) => EffectDefinition.Number( node, key, fallback );
	static Vector3 V( XmlNode node, string key, Vector3 fallback = default ) => EffectDefinition.Vector( node, key, fallback );
	readonly record struct Range( float Min, float Max )
	{
		public float Sample( Func<float> random ) => Math.Min( Min, Max ) + MathF.Abs( Max - Min ) * random();
		public static Range Read( XmlNode node, float fallback = 0 ) => new( N( node, "min", fallback ), N( node, "max", N( node, "min", fallback ) ) );
	}
	public sealed class Keys
	{
		readonly (float Time, Vector3 Value)[] keys;
		readonly bool loop;
		readonly Vector3 fallback;
		public Keys( XmlNode node, Vector3 fallback )
		{
			this.fallback = fallback;
			loop = node?.Attribute( "loop" ) == "true";
			keys = node?.Elements( "key" ).Select( k => (N( k, "t" ), V( k, "v" )) ).ToArray() ?? [];
		}
		public Vector3 At( float time )
		{
			if ( keys.Length == 0 ) return fallback;
			if ( loop && keys[^1].Time > 0 ) time %= keys[^1].Time;
			for ( int i = 1; i < keys.Length; i++ )
				if ( keys[i].Time > time )
					return Vector3.Lerp( keys[i - 1].Value, keys[i].Value,
						Math.Clamp( (time - keys[i - 1].Time) / Math.Max( .00001f, keys[i].Time - keys[i - 1].Time ), 0, 1 ) );
			return keys[^1].Value;
		}
	}
	enum InputMode { Constant, Keys, Channel, Scaled }
	readonly record struct Input( InputMode Mode, Vector3 Constant, Keys Curve, float Scale )
	{
		public Vector3 At( float time, Vector3 channel ) => Mode switch
		{
			InputMode.Keys => Curve.At( time ) * Scale,
			InputMode.Channel => channel,
			InputMode.Scaled => channel * Curve.At( time ),
			_ => Constant * Scale
		};
		public static Input Read( XmlNode visual, string field, Vector3 fallback, float scale = 1, bool defaultChannel = false )
		{
			string mode = visual.Attribute( field + "_input" );
			var kind = mode switch { "keys" => InputMode.Keys, "channel" => InputMode.Channel, "scaled_channel" => InputMode.Scaled,
				"constant" => InputMode.Constant, _ => defaultChannel ? InputMode.Channel : InputMode.Constant };
			return new( kind, V( visual, field, fallback ),
				new Keys( visual.Element( field + (kind == InputMode.Scaled ? "_scale_keys" : "_keys") ), kind == InputMode.Scaled ? Vector3.One : fallback ), scale );
		}
	}
	enum Op { Acceleration, Integrate, WorldTransform, Spin }
	readonly record struct Operation( Op Kind, Vector3 Acceleration, bool Local, bool ParticleAge, Keys Scale );

	public sealed class State
	{
		public Vector3 Position, LocalPosition, Velocity, Size, Color;
		public float Age, Angle, Spin, Opacity;
		public int Frame;
	}
	public readonly record struct Visual( Vector3 Size, Vector3 Color, float Alpha, float Angle, int Frame );

	public static EffectParticlePlan Compile( XmlNode atom, out string fallback )
	{
		fallback = null;
		var visuals = atom.Element( "visualizerstack" )?.Children.ToArray() ?? [];
		if ( visuals.Length != 1 || visuals[0].Name != "billboard" ) { fallback = "multiple or non-billboard visuals"; return null; }
		var visual = visuals[0];
		if ( string.IsNullOrEmpty( visual.Attribute( "texture" ) ) ) { fallback = "missing texture"; return null; }
		if ( atom.Elements( "effect_spawn" ).Any() ) { fallback = "child-effect events"; return null; }
		var initial = atom.Element( "initializerstack" );
		foreach ( var node in initial?.Children ?? [] )
			if ( node.Name is not ("boxrandomposition" or "localboxrandomposition" or "boxrandomvelocity" or "boxrandomaspectsize"
				or "boxrandomsize" or "boxrandomangle" or "boxrandomanglevelocity" or "boxrandomage" or "constantage"
				or "boxrandomopacity" or "boxrandomcolor" or "boxrandomcolorgradient" or "centervelocity" or "boxrandomrotation" or "boxrandomuvoffset") )
			{ fallback = $"initializer {node.Name}"; return null; }
		var ops = new List<Operation>();
		bool ages = false;
		foreach ( var op in atom.Element( "simulatorstack" )?.Children ?? [] )
		{
			switch ( op.Name )
			{
				case "ager": ages = true; break;
				case "rotationbyvelocity": break; // The existing camera-facing billboard uses its scalar angle channel.
				case "constantacceleration":
					ops.Add( new( Op.Acceleration, Coordinates.Position( V( op, "acceleration" ) ), op.Attribute( "relative" ) == "effect", false, null ) ); break;
				case "velocityintegrator":
				case "scaledvelocityintegrator":
					ops.Add( new( Op.Integrate, default, op.Attribute( "channel" ) == "local", op.Attribute( "per_particle_age" ) == "true",
						new Keys( op.Name == "scaledvelocityintegrator" ? op.Element( "scale_keys" ) : null, Vector3.One ) ) ); break;
				case "worldtransform": ops.Add( new( Op.WorldTransform, default, false, false, null ) ); break;
				case "anglevelocityintegrator": ops.Add( new( Op.Spin, default, false, false, null ) ); break;
				default: fallback = $"simulator {op.Name}"; return null;
			}
		}
		var position = initial?.Element( "boxrandomposition" ) ?? initial?.Element( "localboxrandomposition" );
		var velocity = initial?.Element( "boxrandomvelocity" );
		var size = initial?.Element( "boxrandomaspectsize" );
		var gradient = initial?.Element( "boxrandomcolorgradient" );
		var color = initial?.Element( "boxrandomcolor" );
		var center = initial?.Element( "centervelocity" );
		bool frames = visual.Attribute( "uv_offset_input" ) is "channel" or "keys";
		bool randomFrame = visual.Attribute( "uv_offset_input" ) == "channel";
		var frameSource = randomFrame ? initial?.Element( "boxrandomuvoffset" ) : visual;
		var uvSize = V( visual, "uv_size", Vector3.One );
		int frameCount = Math.Clamp( (int)N( frameSource, "num_frames", 1 ), 1, 256 );
		int columns = Math.Max( 1, (int)MathF.Round( 1 / Math.Max( .001f, uvSize.x ) ) );
		var frameStart = V( frameSource, "frame_start" );
		return new()
		{
			Texture = visual.Attribute( "texture" ), Uv = V( visual, "uv_offset" ), UvSize = uvSize,
			FrameOffsets = frames ? Enumerable.Range( 0, frameCount ).Select( f => frameStart + new Vector3( f % columns * uvSize.x, f / columns * uvSize.y, 0 ) ).ToArray() : [],
			randomFrame = randomFrame, loopFrames = visual.Attribute( "loop" ) == "true", framesPerSecond = N( visual, "fps", 1 ),
			initialFrameCount = Math.Max( 1, (int)N( initial?.Element( "boxrandomuvoffset" ), "num_frames", 1 ) ),
			Additive = visual.Attribute( "blend_mode" ) is "add" or "add_no_alpha",
			Lifetime = N( atom, "lifetime", 1 ), VelocityInheritance = N( atom, "inherit_velocity_multiplier", 1 ),
			positionMin = V( position, "min" ), positionMax = V( position, "max" ), positionWorld = position?.Attribute( "relative" ) == "world",
			velocityMin = V( velocity, "min" ), velocityMax = V( velocity, "max" ), velocityWorld = velocity?.Attribute( "relative" ) == "world",
			aspectSize = size is not null, aspect = V( size, "size", Vector3.One ), sizeRange = Range.Read( size, 1 ),
			sizeMin = V( initial?.Element( "boxrandomsize" ), "min" ), sizeMax = V( initial?.Element( "boxrandomsize" ), "max" ),
			age = initial?.Element( "constantage" ) is { } constant ? new( N( constant, "age" ), N( constant, "age" ) ) : Range.Read( initial?.Element( "boxrandomage" ) ),
			angle = Range.Read( initial?.Element( "boxrandomangle" ) ), spin = Range.Read( initial?.Element( "boxrandomanglevelocity" ) ),
			opacity = Range.Read( initial?.Element( "boxrandomopacity" ), 255 ),
			colorGradient = gradient is not null, colorMultiplier = Range.Read( gradient, 1 ),
			colorMin = gradient is not null ? V( gradient, "color", new Vector3( 255 ) ) : V( color, "min", color is null ? new Vector3( 255 ) : default ),
			colorMax = V( color, "max", color is null ? new Vector3( 255 ) : default ),
			hasCenterVelocity = center is not null, center = V( center, "center" ), centerInward = center?.Attribute( "direction" ) == "to",
			centerSpeed = Range.Read( center ), centerJitter = N( center, "jitter" ),
			sizeInput = Input.Read( visual, "size", Vector3.One, Coordinates.Scale, true ),
			colorInput = Input.Read( visual, "color", new Vector3( 255 ) ),
			opacityInput = Input.Read( visual, "opacity", new Vector3( 255 ) ),
			angleInput = Input.Read( visual, "rotation", default, 1, true ),
			visualParticleAge = visual.Attribute( "per_particle_age" ) == "true", ages = ages, operations = ops.ToArray()
		};
	}

	static Vector3 RandomVector( Vector3 min, Vector3 max, Func<float> random ) =>
		Vector3.Lerp( min, max, new Vector3( random(), random(), random() ) );

	static Vector3 RandomSphere( Func<float> random )
	{
		Vector3 value;
		do { value = RandomVector( -Vector3.One, Vector3.One, random ); } while ( value.LengthSquared > 1 );
		return value;
	}

	public State Create( Transform transform, Vector3 inheritedVelocity, Func<float> random )
	{
		var local = Coordinates.Position( RandomVector( positionMin, positionMax, random ) );
		var velocity = Coordinates.Position( RandomVector( velocityMin, velocityMax, random ) );
		var state = new State
		{
			LocalPosition = local, Position = positionWorld ? transform.Position + local : transform.PointToWorld( local ),
			Velocity = (velocityWorld ? velocity : transform.Rotation * velocity) + inheritedVelocity * VelocityInheritance,
			Size = (aspectSize ? aspect * sizeRange.Sample( random ) : RandomVector( sizeMin, sizeMax, random )) * Coordinates.Scale,
			Age = age.Sample( random ), Angle = angle.Sample( random ), Spin = spin.Sample( random ),
			Color = colorGradient ? colorMin * colorMultiplier.Sample( random ) : RandomVector( colorMin, colorMax, random ),
			Opacity = opacity.Sample( random ), Frame = Math.Min( initialFrameCount - 1, (int)(random() * initialFrameCount) )
		};
		if ( hasCenterVelocity )
		{
			var direction = (state.Position - transform.PointToWorld( Coordinates.Position( center ) )).Normal;
			if ( centerInward ) direction = -direction;
			state.Velocity = direction * centerSpeed.Sample( random ) * Coordinates.Scale
				+ RandomSphere( random ) * centerJitter * Coordinates.Scale;
		}
		return state;
	}

	public void Step( State state, Transform transform, float atomAge, float delta )
	{
		if ( ages ) state.Age += delta;
		foreach ( var op in operations )
			switch ( op.Kind )
			{
				case Op.Acceleration:
					state.Velocity += (op.Local ? transform.Rotation * op.Acceleration : op.Acceleration) * delta; break;
				case Op.Integrate:
					var move = state.Velocity * op.Scale.At( op.ParticleAge ? state.Age : atomAge ).x * delta;
					if ( op.Local ) state.LocalPosition += transform.Rotation.Inverse * move;
					else state.Position += move;
					break;
				case Op.WorldTransform: state.Position = transform.PointToWorld( state.LocalPosition ); break;
				case Op.Spin: state.Angle += state.Spin * delta; break;
			}
	}

	public Visual Evaluate( State state, float atomAge )
	{
		float time = visualParticleAge ? state.Age : atomAge;
		int frame = randomFrame ? state.Frame : (int)(time * framesPerSecond);
		frame = FrameOffsets.Length == 0 ? 0 : loopFrames ? frame % FrameOffsets.Length : Math.Min( frame, FrameOffsets.Length - 1 );
		return new( sizeInput.At( time, state.Size ), colorInput.At( time, state.Color ) / 255,
			Math.Clamp( opacityInput.At( time, new Vector3( state.Opacity ) ).x / 255, 0, 1 ),
			angleInput.At( time, new Vector3( state.Angle ) ).x * 180 / MathF.PI, Math.Max( 0, frame ) );
	}
}

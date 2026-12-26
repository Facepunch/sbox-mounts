using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>A single thing that flies around. Where it is follows from its age, until it bumps into something.</summary>
sealed class EffectParticle
{
	const float Gravity = 800, SlowestBounce = 25, Gamma = 1.6f;

	public readonly ZoneEffectElement Element;
	readonly LiveEffect _effect;
	/// <summary>Below zero until it's time to appear.</summary>
	public float Age;
	public readonly float Life;
	readonly float _firstAge;
	readonly Vector3 _start;
	readonly Rotation _axis;
	/// <summary>Moves along with the effect, so all of the above is relative to it.</summary>
	readonly bool _attached;
	readonly Vector3 _luck = new( Game.Random.Float(), Game.Random.Float(), Game.Random.Float() );
	readonly Vector3 _worldLuck = new( Game.Random.Float(), Game.Random.Float(), Game.Random.Float() );
	readonly float _sizeLuck = Game.Random.Float(), _heightLuck, _colorLuck = Game.Random.Float(), _turnLuck = Game.Random.Float();
	readonly float _turn, _gravity, _bounce;
	readonly int _frame;
	readonly Angles _angles;
	readonly Vector3 _spin;
	bool _loose, _still;
	Vector3 _speed;

	public Vector3 Position { get; private set; }
	/// <summary>Where it's going, which stretched pictures point to.</summary>
	public Vector3 Direction { get; private set; }
	public bool Started { get; private set; }
	public bool Dead { get; private set; }
	/// <summary>How far it still has to go before it leaves something behind.</summary>
	float _untilEmit;

	public SceneObject Object;
	/// <summary>How far along a trail this one is.</summary>
	public float Along;
	public ZoneMaterial Material { get; }
	public string Name { get; }

	static float Luck( EffectRange range ) => range.At( Game.Random.Float() );
	static Vector3 ToVector( float[] v ) => new( v[0], v[1], v[2] );
	static Vector3 Mix( float[] from, float[] width, Vector3 luck ) => ToVector( from ) + ToVector( width ) * luck;

	/// <param name="age">How old it is by the first time it moves.</param>
	public EffectParticle( LiveEffect effect, ZoneEffectElement element, Transform place, float age )
	{
		(_effect, Element, _firstAge) = (effect, element, age);
		Age = -MathF.Max( 0, Luck( element.Delay ) );
		Life = MathF.Max( MathF.Max( 0.001f, effect.LeastLife ), Luck( element.Life ) );
		_heightLuck = element.Flags.HasFlag( EffectFlags.UnevenScale ) ? Game.Random.Float() : _sizeLuck;
		_turn = Luck( element.Rotation );
		_gravity = Luck( element.Gravity ) * Gravity;
		_bounce = Luck( element.Bounce );
		_angles = new Angles( Luck( element.Angles[0] ).RadianToDegree(), Luck( element.Angles[1] ).RadianToDegree(), Luck( element.Angles[2] ).RadianToDegree() );
		_spin = new Vector3( Luck( element.Spin[0] ), Luck( element.Spin[1] ), Luck( element.Spin[2] ) ) * 1000;
		_frame = (element.AtlasBehavior & 3) == 1 && element.AtlasCount > 1 ? Game.Random.Int( 0, (element.AtlasCount & 255) - 1 ) : element.AtlasStart;
		_untilEmit = element.EmitDistance.Base > 0 ? Luck( element.EmitDistance ) : float.MaxValue;
		if ( element.Materials.Length > 0 ) Material = Game.Random.FromArray( element.Materials );
		if ( element.Names.Length > 0 ) Name = Game.Random.FromArray( element.Names );

		var origin = new Vector3( Luck( element.Origin[0] ), Luck( element.Origin[1] ), Luck( element.Origin[2] ) );
		var offset = Vector3.Zero;
		if ( element.Flags.HasFlag( EffectFlags.OffsetSphere ) ) offset = Vector3.Random.Normal * Luck( element.OffsetRadius );
		else if ( element.Flags.HasFlag( EffectFlags.OffsetCylinder ) )
		{
			float around = Game.Random.Float( MathF.Tau ), radius = Luck( element.OffsetRadius );
			offset = new Vector3( Luck( element.OffsetHeight ), MathF.Cos( around ) * radius, MathF.Sin( around ) * radius );
		}
		var run = element.Flags & (EffectFlags.RunRelativeToEffect | EffectFlags.RunRelativeToSpawn);
		_attached = run == EffectFlags.RunRelativeToEffect;
		// With an angle of their own they're meant to lie on the ground or so
		if ( run == 0 && element.Shape == EffectShape.Oriented && _angles == Angles.Zero ) _flat = place.Rotation;
		if ( _attached ) (_start, _axis) = (origin + offset, Rotation.Identity);
		else
		{
			_start = place.Position + (element.Flags.HasFlag( EffectFlags.SpawnRelative ) ? place.Rotation * origin : origin) + place.Rotation * offset;
			_axis = run switch
			{
				0 => Rotation.Identity,
				EffectFlags.RunRelativeToSpawn => place.Rotation,
				_ => offset.IsNearlyZero() ? place.Rotation : Rotation.LookAt( place.Rotation * offset )
			};
		}
	}

	public float Share => Math.Clamp( Age / Life, 0, 1 );

	/// <summary>How fast it goes at a moment, in units per millisecond, and how far it has come.</summary>
	static (Vector3 Speed, Vector3 Way) Travel( EffectMotion[] motion, Vector3 luck, float share, float life )
	{
		int steps = motion.Length - 1;
		if ( steps < 0 ) return default;
		if ( steps == 0 ) return (Mix( motion[0].Speed, motion[0].SpeedWidth, luck ), Vector3.Zero);
		int step = Math.Min( (int)(share * steps), steps - 1 );
		float part = share * steps - step;
		var from = Mix( motion[step].Speed, motion[step].SpeedWidth, luck );
		var speed = Vector3.Lerp( from, Mix( motion[step + 1].Speed, motion[step + 1].SpeedWidth, luck ), part );
		return (speed, (Mix( motion[step].Way, motion[step].WayWidth, luck ) + (from + speed) / 2 * part) * (life * 1000 / steps));
	}

	/// <summary>Move on, and tell the effect what comes of it.</summary>
	public void Update( float delta )
	{
		if ( Dead ) return;
		Age += delta;
		if ( Age < 0 ) return;
		// Many don't last as long as a frame, but have to be seen once
		if ( !Started ) Age = _firstAge < Life ? _firstAge : 0;
		if ( Age >= Life )
		{
			Dead = true;
			if ( Started && Element.OnDeath is not null ) _effect.PlayChild( Element.OnDeath, new Transform( Position, Rotation.LookAt( Vector3.Up ) ) );
			return;
		}

		var before = Position;
		var speed = Move( delta );
		if ( speed.Length > 0.01f ) Direction = speed.Normal;
		else if ( !Started ) Direction = _attached ? _effect.Place.Rotation.Forward : _axis.Forward;
		if ( !Started )
		{
			Started = true;
			_effect.Begin( this );
			return;
		}
		if ( Element.Flags.HasFlag( EffectFlags.Collides ) && !_still ) Collide( before, speed );
		if ( Dead ) return;
		if ( (_untilEmit -= before.Distance( Position )) > 0 || Element.Emitted is null ) return;
		_untilEmit = MathF.Max( 4, Luck( Element.EmitDistance ) );
		_effect.PlayChild( Element.Emitted, new Transform( Position, Rotation.LookAt( Direction ) ) );
	}

	/// <returns>How fast it goes, in units per second.</returns>
	Vector3 Move( float delta )
	{
		if ( _loose )
		{
			if ( _still ) return Vector3.Zero;
			_speed += Vector3.Down * _gravity * delta;
			Position += _speed * delta;
			return _speed;
		}
		float share = Share;
		var local = Travel( Element.LocalMotion, _luck, share, Life );
		var world = Travel( Element.WorldMotion, _worldLuck, share, Life );
		var spot = _start + _axis * local.Way;
		var speed = _axis * local.Speed * 1000;
		if ( _attached )
		{
			var place = _effect.Place;
			spot = place.Position + place.Rotation * spot;
			speed = place.Rotation * speed;
		}
		Position = spot + world.Way + Vector3.Down * (_gravity * Age * Age / 2);
		return speed + world.Speed * 1000 + Vector3.Down * _gravity * Age;
	}

	void Collide( Vector3 before, Vector3 speed )
	{
		if ( before.Distance( Position ) < 0.05f ) return;
		var hit = _effect.Scene.Trace.Ray( before, Position ).WithoutTags( "player", "npc", "ragdoll", "debris", "trigger", "playerclip", "playercontroller" ).Run();
		if ( !hit.Hit || hit.StartedSolid ) return;
		Position = hit.HitPosition + hit.Normal * 0.2f;
		if ( Element.OnImpact is not null && speed.Length > SlowestBounce ) _effect.PlayChild( Element.OnImpact, new Transform( Position, Rotation.LookAt( hit.Normal ) ) );
		if ( Element.Flags.HasFlag( EffectFlags.DiesOnTouch ) )
		{
			Dead = true;
			return;
		}
		_loose = true;
		_speed = Vector3.Reflect( speed, hit.Normal ) * _bounce;
		_still = _speed.Length < SlowestBounce;
	}

	/// <summary>What it looks like now.</summary>
	/// <param name="glows">It adds its light to what is behind it.</param>
	/// <param name="size">Half of its width and height.</param>
	public Color Look( bool glows, out Vector2 size, out float scale, out float turn )
	{
		(size, scale, turn) = (Vector2.Zero, 1, _turn);
		var looks = Element.Looks;
		if ( looks.Length == 0 ) return Color.White;
		int steps = Math.Max( 1, looks.Length - 1 ), step = Math.Min( (int)(Share * steps), steps - 1 ), next = Math.Min( step + 1, looks.Length - 1 );
		float part = Share * steps - step;
		var (a, b) = (looks[step], looks[next]);
		float Sample( Func<EffectLook, float> of, float luck ) => MathX.Lerp( of( a.Base ) + of( a.Width ) * luck, of( b.Base ) + of( b.Width ) * luck, part );
		size = new Vector2( Sample( x => x.Width, _sizeLuck ), 0 );
		size.y = Element.Flags.HasFlag( EffectFlags.UnevenScale ) ? Sample( x => x.Height, _heightLuck ) : size.x;
		scale = Sample( x => x.Scale, _sizeLuck );
		float from = a.Base.Turn + a.Width.Turn * _turnLuck, to = b.Base.Turn + b.Width.Turn * _turnLuck;
		turn += (a.Base.Turned + a.Width.Turned * _turnLuck + (from + MathX.Lerp( from, to, part )) / 2 * part) * (Life * 1000 / steps);
		// Colours are two to choose between, not one and a width
		float Channel( int i ) => MathX.Lerp( MathX.Lerp( a.Base.Color[i], a.Width.Color[i], _colorLuck ), MathX.Lerp( b.Base.Color[i], b.Width.Color[i], _colorLuck ), part );
		// Those that cover come out too dark otherwise
		float Light( int i ) => glows ? Channel( i ) : MathF.Pow( MathF.Max( 0, Channel( i ) ), 1 / Gamma );
		return new Color( Light( 0 ), Light( 1 ), Light( 2 ), Channel( 3 ) );
	}

	/// <summary>The part of its picture to show now: left, top, right and bottom.</summary>
	public Vector4 Frame()
	{
		int count = Element.AtlasCount & 255;
		if ( count <= 1 ) return new( 0, 0, 1, 1 );
		int columns = 1 << Element.AtlasColumns, rows = 1 << Element.AtlasRows;
		int frame = _frame + (int)((Element.AtlasBehavior & 4) != 0 ? Share * count * Math.Max( 1, Element.AtlasLoops ) : Age * Element.AtlasFps);
		if ( (Element.AtlasBehavior & 8) != 0 ) frame = Math.Min( frame, _frame + count * Math.Max( 1, Element.AtlasLoops ) - 1 );
		frame %= Math.Min( count, columns * rows );
		float x = frame % columns, y = frame / columns;
		return new( x / columns, y / rows, (x + 1) / columns, (y + 1) / rows );
	}

	/// <summary>The way it was sent off, which is how anything it plays is turned. Its own angles are only for what you see.</summary>
	public Rotation Heading => _attached ? _effect.Place.Rotation : _axis;
	/// <summary>Set for flat ones that would all look the same way in the world, like the rings of a ray gun.</summary>
	readonly Rotation? _flat;
	public Rotation Facing => (_flat ?? Heading) * _angles.ToRotation() * new Angles( (_spin.x * Age).RadianToDegree(), (_spin.y * Age).RadianToDegree(), (_spin.z * Age).RadianToDegree() ).ToRotation();
}

using Vec4 = System.Numerics.Vector4;

namespace Marathon.Formats;

/// <summary>
/// A particle emitter (tag class 0x808081EF): a small program that says how many particles to make and
/// what each one looks like at every age. See docs/effects.md.
///
/// The program is in parts: one for the emitter, one for a particle's birth, one for each frame of its
/// life. They write to numbered registers, and the "input" ones go straight to the vertex shader.
/// </summary>
public sealed class TigerEmitter
{
	const int Life = 0, Input = 1, Scratch = 2, Kinds = 6, Registers = 32;

	/// <summary>One particle: everything the program keeps for it.</summary>
	public sealed class Particle
	{
		internal readonly Vec4[] Values = new Vec4[Kinds * Registers];
		public float Age, Lifetime;
		public bool Dead => Age >= Lifetime;

		/// <summary>What the vertex shader gets as its input of that number.</summary>
		public Vec4 In( int n ) => Values[Input * Registers + n];
	}

	readonly byte[] code;
	readonly Vec4[] constants;
	readonly (int From, int To) emitter, birth, place, update;
	readonly Particle state = new();
	readonly Stack<Vec4> stack = new();
	float rate;

	/// <summary>The longest any of its particles lives, in seconds.</summary>
	public float MaxLife { get; }

	/// <summary>Whether it keeps one particle going round and round instead of sending out new ones.</summary>
	public bool Single => birth.From == birth.To;

	/// <summary>How many particles a second the last <see cref="Step"/> asked for.</summary>
	public float Rate => rate;

	/// <summary>Instructions met that aren't understood.</summary>
	public int Unknown { get; private set; }

	int AlongInput => Single ? 1 : 3;
	int PlaceInput => Single ? 2 : 4;

	/// <summary>Which way a particle points and where it is, from the mounting point, in metres.</summary>
	public (Vector3 Along, Vector3 Place) Where( Particle p )
	{
		var (a, b) = (p.In( AlongInput ), p.In( PlaceInput ));
		return (new Vector3( a.X, a.Y, a.Z ), new Vector3( b.X, b.Y, b.Z ));
	}

	public static TigerEmitter Read( byte[] d )
	{
		if ( d is null || d.Length < 0x140 ) return null;
		var (codeAt, codeLength) = Find( d, 0x80800009, 1 );
		var (constantsAt, count) = Find( d, 0x80800090, 1 );
		return codeLength <= 0 || constantsAt < 0 ? null : new TigerEmitter( d, codeAt, codeLength, constantsAt, count );
	}

	TigerEmitter( byte[] d, int codeAt, int codeLength, int constantsAt, int count )
	{
		code = d.AsSpan( codeAt, codeLength ).ToArray();
		constants = new Vec4[count];
		for ( int i = 0; i < count; i++ )
		{
			int o = constantsAt + i * 16;
			constants[i] = new( BitConverter.ToSingle( d, o ), BitConverter.ToSingle( d, o + 4 ), BitConverter.ToSingle( d, o + 8 ), BitConverter.ToSingle( d, o + 12 ) );
		}
		MaxLife = BitConverter.ToSingle( d, 0x130 );

		int at = 0;
		(int, int) Next( int length ) { int from = Math.Min( at, codeLength ); at = Math.Min( codeLength, from + length ); return (from, at); }
		Next( BitConverter.ToUInt16( d, 0x78 ) );
		emitter = Next( BitConverter.ToUInt16( d, 0x7A ) );
		birth = Next( BitConverter.ToUInt16( d, 0x7C ) );
		place = Next( BitConverter.ToUInt16( d, 0x7E ) );
		update = Next( BitConverter.ToInt32( d, 0x80 ) );
	}

	/// <summary>The nth array of a class: where its data starts and how many it holds.</summary>
	static (int At, int Count) Find( byte[] d, uint kind, int nth )
	{
		for ( int o = 0; o + 20 <= d.Length; o += 4 )
		{
			if ( BitConverter.ToUInt32( d, o ) != 0x8080BFCD || BitConverter.ToUInt32( d, o + 12 ) != kind || nth-- > 0 ) continue;
			long count = BitConverter.ToInt64( d, o + 4 );
			int size = kind == 0x80800090 ? 16 : 1;
			return count > 0 && o + 20 + count * size <= d.Length ? (o + 20, (int)count) : (-1, 0);
		}
		return (-1, 0);
	}

	/// <summary>Runs the emitter's own part. Do this once a frame, before its particles.</summary>
	public void Step( float time, Func<uint, float> named )
	{
		rate = 0;
		Run( emitter, state, time, named );
	}

	public Particle Spawn( Func<uint, float> named )
	{
		var p = new Particle { Lifetime = MaxLife };
		var random = System.Random.Shared;
		p.Values[Input * Registers + 10] = new( 0, random.NextSingle(), random.NextSingle(), random.NextSingle() );
		p.Values[Input * Registers + 11] = new( random.NextSingle(), random.NextSingle(), 0, 0 );
		Run( birth, p, 0, named );
		// Born at the mounting point, along its X; some emitters turn that and move it.
		(p.Values[Scratch * Registers + 2], p.Values[Scratch * Registers + 3]) = (p.Values[Scratch * Registers + 2] with { X = 1, Y = 0, Z = 0 }, p.Values[Scratch * Registers + 3] with { X = 0, Y = 0, Z = 0 });
		Run( place, p, 0, named );
		if ( p.Values[Life * Registers].Z is var life and > 0 ) p.Lifetime = MathF.Min( life, MaxLife );
		return p;
	}

	/// <summary>Works out a particle's looks at its present age.</summary>
	public void Update( Particle p, float time, Func<uint, float> named )
	{
		float age = Math.Clamp( p.Age / MathF.Max( p.Lifetime, 0.001f ), 0, 1 );
		for ( int n = AlongInput; n <= (Single ? PlaceInput : AlongInput); n++ ) p.Values[Input * Registers + n].W = age;
		Run( update, p, time, named );
	}

	void Run( (int From, int To) part, Particle p, float time, Func<uint, float> named )
	{
		stack.Clear();
		var v = p.Values;
		Vec4 K( int i ) => i < constants.Length ? constants[i] : default;
		Vec4 Pop() => stack.Count > 0 ? stack.Pop() : default;
		for ( int i = part.From; i < part.To; )
		{
			int op = code[i], next = i + 1 < code.Length ? code[i + 1] : 0;
			int word = i + 2 < code.Length ? next | code[i + 2] << 8 : 0;
			switch ( op )
			{
				case 0x01 or 0x06: { var b = Pop(); stack.Push( Pop() + b ); i++; break; }
				case 0x02: { var b = Pop(); stack.Push( Pop() - b ); i++; break; }
				case 0x03 or 0x05: { var b = Pop(); stack.Push( Pop() * b ); i++; break; }
				case 0x04: { var b = Pop(); var a = Pop(); stack.Push( new( D( a.X, b.X ), D( a.Y, b.Y ), D( a.Z, b.Z ), D( a.W, b.W ) ) ); i++; break; }
				case 0x08: { var b = Pop(); stack.Push( Vec4.Min( Pop(), b ) ); i++; break; }
				case 0x09: { var b = Pop(); stack.Push( Vec4.Max( Pop(), b ) ); i++; break; }
				case 0x0A: { var b = Pop(); var a = Pop(); stack.Push( new( a.X < b.X ? 1 : 0, a.Y < b.Y ? 1 : 0, a.Z < b.Z ? 1 : 0, a.W < b.W ? 1 : 0 ) ); i++; break; }
				case 0x0C: { var b = Pop(); var a = Pop(); stack.Push( new( a.X, b.X, b.Y, b.Z ) ); i++; break; }
				case 0x0D: { var b = Pop(); var a = Pop(); stack.Push( new( a.X, a.Y, b.X, b.Y ) ); i++; break; }
				case 0x0E: { var b = Pop(); var a = Pop(); stack.Push( new( a.X, a.Y, a.Z, b.X ) ); i++; break; }
				case 0x0F: { var c = Pop(); var x = Pop(); stack.Push( ((new Vec4( c.X ) * x + new Vec4( c.Y )) * x + new Vec4( c.Z )) * x + new Vec4( c.W ) ); i++; break; }
				case 0x13 or 0x14: { var t = Pop(); if ( op == 0x14 ) t = DxilMaterial.Saturate( t ); var b = Pop(); var a = Pop(); stack.Push( a + (b - a) * t ); i++; break; }
				case 0x15: { var c = Pop(); var b = Pop(); stack.Push( Pop() * b + c ); i++; break; }
				case 0x16: { var hi = Pop(); var lo = Pop(); stack.Push( Vec4.Clamp( Pop(), lo, hi ) ); i++; break; }
				case 0x18: stack.Push( Vec4.Abs( Pop() ) ); i++; break;
				case 0x19: stack.Push( DxilMaterial.Each( Pop(), x => MathF.Sign( x ) ) ); i++; break;
				case 0x1A: stack.Push( DxilMaterial.Each( Pop(), MathF.Floor ) ); i++; break;
				case 0x1B: stack.Push( DxilMaterial.Each( Pop(), MathF.Ceiling ) ); i++; break;
				case 0x1C: stack.Push( DxilMaterial.Each( Pop(), x => MathF.Round( x ) ) ); i++; break;
				case 0x1D: stack.Push( DxilMaterial.Each( Pop(), x => x - MathF.Floor( x ) ) ); i++; break;
				case 0x20: stack.Push( -Pop() ); i++; break;
				case 0x21: stack.Push( DxilMaterial.Each( Pop(), x => MathF.Sin( x * MathF.Tau ) ) ); i++; break;
				case 0x22: stack.Push( DxilMaterial.Each( Pop(), x => MathF.Cos( x * MathF.Tau ) ) ); i++; break;
				case 0x28: stack.Push( new( Pop().X ) ); i++; break;
				case 0x29: { var a = Pop(); stack.Push( new( DxilMaterial.At( a, next >> 6 & 3 ), DxilMaterial.At( a, next >> 4 & 3 ), DxilMaterial.At( a, next >> 2 & 3 ), DxilMaterial.At( a, next & 3 ) ) ); i += 2; break; }
				case 0x2A: stack.Push( DxilMaterial.Saturate( Pop() ) ); i++; break;
				case 0x2E: stack.Push( DxilMaterial.Each( Pop(), x => 4 * MathF.Abs( x - MathF.Floor( x + 0.5f ) ) - 1 ) ); i++; break;
				case 0x2F: stack.Push( new( Jitter( Pop().X ) ) ); i++; break;
				case 0x30: stack.Push( new( Wander( Pop().X ) ) ); i++; break;
				case 0x33: { var turn = Pop(); var a = Pop(); stack.Push( Turn( a, turn ) ); i++; break; }
				case 0x42: stack.Push( K( word ) ); i += 3; break;
				case 0x43: { var t = Pop(); stack.Push( K( word ) + (K( word + 1 ) - K( word )) * t ); i += 3; break; }
				case 0x45: stack.Push( new( DxilMaterial.Spline( Pop().X, constants, word, 4 ) ) ); i += 3; break;
				case 0x46: stack.Push( new( DxilMaterial.Spline( Pop().X, constants, word, 8 ) ) ); i += 3; break;
				case 0x48: stack.Push( DxilMaterial.Gradient( Pop().X, constants, word, 4 ) ); i += 3; break;
				case 0x49: stack.Push( DxilMaterial.Gradient( Pop().X, constants, word, 8 ) ); i += 3; break;
				case 0x4B: stack.Push( default ); i++; break;
				case 0x4C: { int r = Register( next, code[i + 2] ); stack.Push( r < 0 ? default : Take( next == 5 ? state.Values[r] : v[r], code[i + 3] ) ); i += 4; break; }
				case 0x4D:
					{
						int r = Register( next, code[i + 2] );
						var value = Pop();
						if ( r >= 0 )
						{
							ref var target = ref (next == 5 ? ref state.Values[r] : ref v[r]);
							target = Put( target, value, code[i + 3] );
						}
						if ( ReferenceEquals( p, state ) && next == Scratch && code[i + 3] == 7 ) rate = value.X;
						i += 4;
						break;
					}
				case 0x4E: Pop(); i += 2; break; // how big a volume to be born in; the jets' is a point
				case 0x51: stack.Push( new( time ) ); i += 2; break;
				case 0x56: stack.Push( new( named( (uint)(code[i + 1] << 24 | code[i + 2] << 16 | code[i + 3] << 8 | code[i + 4]) ) ) ); i += 5; break;
				case 0x59: { var b = Pop(); stack.Push( Pop() + b ); i++; break; }
				case 0x5F: i++; break;
				default: Unknown++; return;
			}
		}
	}

	/// <summary>Turns a vector about an axis; the angle, in turns, is in the axis's w.</summary>
	static Vec4 Turn( Vec4 v, Vec4 turn )
	{
		var r = Rotation.FromAxis( new Vector3( turn.X, turn.Y, turn.Z ), turn.W * 360 ) * new Vector3( v.X, v.Y, v.Z );
		return new( r.x, r.y, r.z, v.W );
	}

	static int Register( int kind, int n ) => kind < Kinds && n < Registers ? kind * Registers + n : -1;
	static float D( float a, float b ) => b == 0 ? 0 : a / b;

	/// <summary>Parts of a register: 0 all, 1 xyz, 2 xy, 3 zw, 4 to 7 one of x, y, z, w.</summary>
	static Vec4 Take( Vec4 v, int part ) => part switch
	{
		0 or 1 or 2 => v,
		3 => new( v.Z, v.W, 0, 0 ),
		_ => new( DxilMaterial.At( v, part - 4 ) ),
	};

	static Vec4 Put( Vec4 v, Vec4 x, int part ) => part switch
	{
		0 => x,
		1 => new( x.X, x.Y, x.Z, v.W ),
		2 => new( x.X, x.Y, v.Z, v.W ),
		3 => new( v.X, v.Y, x.X, x.Y ),
		4 => v with { X = x.X },
		5 => v with { Y = x.X },
		6 => v with { Z = x.X },
		_ => v with { W = x.X },
	};

	// The game's two noises. Fast sums of sines rather than random numbers, so they repeat exactly.
	static float Jitter( float x )
	{
		var r = x * new Vec4( 4.67f, 2.99f, 1.08f, 1.35f ) + new Vec4( 0.52f, 0.37f, 0.16f, 0.79f );
		var a = DxilMaterial.Each( r, w => w - MathF.Floor( w + 0.5f ) );
		float v = Vec4.Dot( a * 0.25f, Vec4.Abs( a ) * -16 + new Vec4( 8 ) ) + 0.5f;
		return (3 - 2 * v) * v * v;
	}

	static float Wander( float x )
	{
		var a = x * new Vec4( 4.08f, 1.02f, 3 / 5.37f, 3 / 9.67f ) + new Vec4( 0.92f, 0.33f, 0.26f, 0.54f );
		var b = x * new Vec4( 1.83f, 3.09f, 0.39f, 0.87f ) + new Vec4( 0.12f, 0.37f, 0.16f, 0.79f );
		static float Sin( float turns ) => MathF.Sin( turns * MathF.Tau );
		return 0.5f + Vec4.Dot( DxilMaterial.Each( a, Sin ), DxilMaterial.Each( b, Sin ) * new Vec4( 0.02f, 0.02f, 0.28f, 0.28f ) );
	}
}

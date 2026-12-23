namespace Marathon.Formats;

/// <summary>
/// Runs a pixel shader for a square of pixels at once. Every value is an array with one number per
/// pixel, or a single number where all pixels agree, which most of a material's arithmetic does.
/// Both sides of a branch are run and joined afterwards. Loops aren't supported.
/// </summary>
public sealed class DxilRunner
{
	/// <summary>A texture's mips as linear RGBA floats, largest first.</summary>
	public sealed record Image( int Width, int Height, float[][] Mips );

	/// <summary>Floats and integers share the array: integers are kept as their bits.</summary>
	sealed class Value
	{
		public float[] F;
		public Value[] Parts;
		public object Resource;
		/// <summary>Change across and down, kept because every sample asks for them.</summary>
		public Value Across, Down;
		/// <summary>Held by a value of the shader; by more than one of them, or by something else, once shared.</summary>
		public bool Named, Shared;
		public bool Uniform => F.Length == 1;
	}

	/// <summary>Which instructions the wanted outputs need, when each value is last used, and arrays to use again.</summary>
	/// <remarks>The arrays are borrowed until it is disposed, and so are the outputs of a run.</remarks>
	public sealed class Plan : IDisposable
	{
		internal readonly bool[][] Live;
		internal readonly int[] Last;
		internal readonly HashSet<int> Repeated = new();
		internal readonly Stack<float[]> Free = new();
		readonly List<float[]> _all = new();

		internal float[] Take( int count )
		{
			if ( Free.TryPop( out var free ) ) return free;
			var made = System.Buffers.ArrayPool<float>.Shared.Rent( count );
			// Everything goes by the length of the arrays, and the pool's are powers of two.
			if ( made.Length != count )
			{
				System.Buffers.ArrayPool<float>.Shared.Return( made );
				return new float[count];
			}
			Array.Clear( made );
			_all.Add( made );
			return made;
		}

		/// <summary>Everything can be used again. The outputs of the last run are gone after this.</summary>
		internal void Reset()
		{
			Free.Clear();
			foreach ( var array in _all ) Free.Push( array );
		}

		public void Dispose()
		{
			Free.Clear();
			foreach ( var array in _all ) System.Buffers.ArrayPool<float>.Shared.Return( array );
			_all.Clear();
		}

		/// <param name="outputs">The outputs that will be read, as target * 4 + channel.</param>
		public Plan( Dxil shader, IReadOnlyCollection<int> outputs )
		{
			int Bits( int id ) => shader.Values[id]?.Bits ?? 0;
			var needed = new bool[shader.Values.Count];
			Last = new int[shader.Values.Count];
			Live = new bool[shader.Blocks.Count][];
			int number = 0;
			foreach ( var block in shader.Blocks ) number += block.Count;
			var extracted = new HashSet<(int, int)>();
			for ( int b = shader.Blocks.Count - 1; b >= 0; b-- )
			{
				var block = shader.Blocks[b];
				Live[b] = new bool[block.Count];
				for ( int k = block.Count - 1; k >= 0; k-- )
				{
					number--;
					var i = block[k];
					bool live = i.Result >= 0 && needed[i.Result] || i.Op is Dxil.Op.Branch or Dxil.Op.Switch or Dxil.Op.Return or Dxil.Op.Memory;
					if ( i.Op == Dxil.Op.Call ) live |= i.Code == 82 || i.Code == 5 && outputs.Contains( Bits( i.Args[1] ) * 4 + Bits( i.Args[3] ) );
					if ( !(Live[b][k] = live) ) continue;
					if ( i.Op == Dxil.Op.Extract && !extracted.Add( (i.Args[0], i.Code) ) ) Repeated.Add( i.Args[0] );
					for ( int a = 0; a < i.Args.Length; a++ )
					{
						// The other numbers of these are blocks.
						if ( i.Op == Dxil.Op.Phi && a % 2 == 1 || i.Op == Dxil.Op.Branch && a != 2 || i.Op == Dxil.Op.Switch && a % 2 == 1 ) continue;
						int id = i.Args[a];
						if ( id < 0 || id >= needed.Length ) continue;
						needed[id] = true;
						if ( Last[id] == 0 ) Last[id] = number;
					}
				}
			}
		}
	}

	readonly Plan _plan;
	readonly Dxil _shader;
	readonly int _size, _count;
	readonly Value[] _values;
	readonly Dictionary<(int From, int To), Value> _edges = new();

	/// <summary>Constant buffers by slot, four floats a register.</summary>
	public Dictionary<int, float[]> Constants { get; } = new();

	/// <summary>Looks up the texture whose number the material put in a constant.</summary>
	public Func<int, Image> Texture { get; init; }

	/// <summary>Replaces textures by their number and by where they are first read. For finding out what a shader does with each.</summary>
	public Func<int, float, float, Image> Stand { get; init; }

	/// <summary>Inputs by TEXCOORD index: one array per channel.</summary>
	public Dictionary<int, float[][]> Inputs { get; } = new();

	/// <summary>Outputs by [target * 4 + channel]; null where the shader writes nothing.</summary>
	public float[][] Outputs { get; } = new float[32][];

	/// <summary>1 where the shader throws the pixel away; null if it never does.</summary>
	public float[] Discarded { get; private set; }

	public DxilRunner( Dxil shader, int size, Plan plan )
	{
		_plan = plan;
		_shader = shader;
		_size = size;
		_count = size * size;
		_values = new Value[shader.Values.Count];
	}

	static float Bits( int v ) => BitConverter.Int32BitsToSingle( v );
	static int Int( float v ) => BitConverter.SingleToInt32Bits( v );
	static Value Single( float v ) => new() { F = [v] };

	Value Get( int id )
	{
		if ( _values[id] is { } v ) return v;
		if ( _shader.Values[id] is { } c )
		{
			if ( c.Parts is not null )
			{
				var parts = new Value[c.Parts.Length];
				for ( int i = 0; i < parts.Length; i++ ) parts[i] = Get( c.Parts[i] );
				return _values[id] = new Value { Parts = parts, F = [0] };
			}
			return _values[id] = Single( Bits( c.Bits ) );
		}
		return Single( 0 );
	}

	int IntOf( int id ) => Int( Get( id ).F[0] );
	bool IsFloat( int id ) => _shader.Types[_shader.ValueTypes[id]].Kind == Dxil.Kind.Float;

	float[] Take() => _plan.Take( _count );

	/// <summary>Lets a value's array be used again.</summary>
	void Give( Value v )
	{
		if ( v is null || v.Shared || v.Parts is not null ) return;
		if ( v.F.Length == _count ) _plan.Free.Push( v.F );
		v.Shared = true;
		if ( v.Across is { Named: false } ) Give( v.Across );
		if ( v.Down is { Named: false } ) Give( v.Down );
	}

	/// <summary>The common operations are types, so that the loops over them compile to plain arithmetic.</summary>
	interface IPair { static abstract float Of( float x, float y ); }
	struct Sum : IPair { public static float Of( float x, float y ) => x + y; }
	struct Times : IPair { public static float Of( float x, float y ) => x * y; }
	struct Less : IPair { public static float Of( float x, float y ) => x < y ? x : y; }
	struct More : IPair { public static float Of( float x, float y ) => x > y ? x : y; }
	struct Minus : IPair { public static float Of( float x, float y ) => x - y; }
	struct Over : IPair { public static float Of( float x, float y ) => y == 0 ? 0 : x / y; }
	struct Clamp : IPair { public static float Of( float x, float y ) => x > 0 ? x < 1 ? x : 1 : 0; }
	struct Positive : IPair { public static float Of( float x, float y ) => MathF.Abs( x ); }
	struct Fraction : IPair { public static float Of( float x, float y ) => x - MathF.Floor( x ); }
	struct Down : IPair { public static float Of( float x, float y ) => MathF.Floor( x ); }
	struct Root : IPair { public static float Of( float x, float y ) => x > 0 ? MathF.Sqrt( x ) : 0; }
	struct Both : IPair { public static float Of( float x, float y ) => Bits( Int( x ) & Int( y ) ); }
	struct Either : IPair { public static float Of( float x, float y ) => Bits( Int( x ) | Int( y ) ); }
	struct Differ : IPair { public static float Of( float x, float y ) => Bits( Int( x ) ^ Int( y ) ); }

	Value Map<T>( Value a, Value b ) where T : struct, IPair
	{
		if ( a.Uniform && b.Uniform ) return Single( T.Of( a.F[0], b.F[0] ) );
		var r = Take();
		var x = a.F;
		var y = b.F;
		if ( a.Uniform ) { float k = x[0]; for ( int i = 0; i < r.Length && i < y.Length; i++ ) r[i] = T.Of( k, y[i] ); }
		else if ( b.Uniform ) { float k = y[0]; for ( int i = 0; i < r.Length && i < x.Length; i++ ) r[i] = T.Of( x[i], k ); }
		else for ( int i = 0; i < r.Length && i < x.Length && i < y.Length; i++ ) r[i] = T.Of( x[i], y[i] );
		return new Value { F = r };
	}

	Value Map( Value a, Func<float, float> f )
	{
		if ( a.Uniform ) return Single( f( a.F[0] ) );
		var r = Take();
		for ( int i = 0; i < r.Length; i++ ) r[i] = f( a.F[i] );
		return new Value { F = r };
	}

	Value Map( Value a, Value b, Func<float, float, float> f )
	{
		if ( a.Uniform && b.Uniform ) return Single( f( a.F[0], b.F[0] ) );
		var r = Take();
		int sa = a.Uniform ? 0 : 1, sb = b.Uniform ? 0 : 1;
		for ( int i = 0; i < r.Length; i++ ) r[i] = f( a.F[i * sa], b.F[i * sb] );
		return new Value { F = r };
	}

	Value Add( Value a, Value b ) => Map<Sum>( a, b );
	Value Mul( Value a, Value b ) => a.Uniform && a.F[0] == 0 || b.Uniform && b.F[0] == 0 ? Single( 0 ) : Map<Times>( a, b );

	/// <summary>Adds a value that nothing else holds.</summary>
	Value AddTo( Value product, Value to )
	{
		var sum = Add( product, to );
		Give( product );
		return sum;
	}

	Value Pick( Value condition, Value yes, Value no )
	{
		if ( yes.Parts is not null || yes.Resource is not null ) return Int( condition.F[0] ) != 0 ? yes : no;
		if ( condition.Uniform ) return Int( condition.F[0] ) != 0 ? yes : no;
		var r = Take();
		int sa = yes.Uniform ? 0 : 1, sb = no.Uniform ? 0 : 1;
		for ( int i = 0; i < r.Length; i++ ) r[i] = Int( condition.F[i] ) != 0 ? yes.F[i * sa] : no.F[i * sb];
		return new Value { F = r };
	}

	static readonly Value True = Single( Bits( 1 ) ), False = Single( 0 );
	static bool Never( Value v ) => v is null || v.Uniform && Int( v.F[0] ) == 0;
	Value And( Value a, Value b ) => Map<Both>( a, b );
	Value Or( Value a, Value b ) => a is null ? b : Map<Either>( a, b );
	Value Not( Value a ) => Map<Differ>( a, True );

	/// <summary>One at a time for each plan: the outputs are good until the plan's next run.</summary>
	public void Run()
	{
		_plan.Reset();
		int number = 0;
		for ( int b = 0; b < _shader.Blocks.Count; b++ )
		{
			int first = number;
			number += _shader.Blocks[b].Count;
			Value mask = b == 0 ? True : null;
			for ( int from = 0; from < _shader.Blocks.Count && b > 0; from++ )
				if ( _edges.TryGetValue( (from, b), out var edge ) ) mask = Or( mask, edge );
			if ( Never( mask ) ) continue;
			for ( int k = 0; k < _shader.Blocks[b].Count; k++ )
			{
				if ( !_plan.Live[b][k] ) continue;
				var i = _shader.Blocks[b][k];
				Step( b, mask, i );
				foreach ( int id in i.Args )
				{
					if ( id < 0 || id >= _values.Length || _plan.Last[id] != first + k || _values[id] is not { Named: true } spent ) continue;
					Give( spent );
					_values[id] = null;
				}
			}
		}
	}

	void Edge( int from, int to, Value mask )
	{
		if ( to <= from ) throw new NotSupportedException( "loop" );
		_edges[(from, to)] = _edges.TryGetValue( (from, to), out var known ) ? Or( known, mask ) : mask;
	}

	void Step( int block, Value mask, Dxil.Instruction i )
	{
		var a = i.Args;
		Value result = null;
		switch ( i.Op )
		{
			case Dxil.Op.Binary: result = Binary( i.Code, Get( a[0] ), Get( a[1] ), IsFloat( a[0] ) ); break;
			case Dxil.Op.Compare: result = Compare( i.Code, Get( a[0] ), Get( a[1] ) ); break;
			case Dxil.Op.Select: result = Pick( Get( a[2] ), Get( a[0] ), Get( a[1] ) ); break;
			case Dxil.Op.Extract: result = Get( a[0] ).Parts is { } parts ? parts[i.Code] : Single( 0 ); break;
			case Dxil.Op.Cast:
				var v = Get( a[0] );
				result = i.Code switch
				{
					3 => Map( v, static x => Bits( (int)(uint)Math.Clamp( x, 0, 4294967040f ) ) ),
					4 => Map( v, static x => Bits( (int)Math.Clamp( x, -2147483520f, 2147483520f ) ) ),
					5 => Map( v, static x => (uint)Int( x ) ),
					6 => Map( v, static x => (float)Int( x ) ),
					2 => Map( v, static x => Bits( Int( x ) != 0 ? -1 : 0 ) ),
					_ => v
				};
				break;
			case Dxil.Op.Phi:
				for ( int k = 0; k < a.Length; k += 2 )
				{
					if ( !_edges.TryGetValue( (a[k + 1], block), out var edge ) || Never( edge ) ) continue;
					result = result is null ? Get( a[k] ) : Pick( edge, Get( a[k] ), result );
				}
				result ??= Single( 0 );
				break;
			case Dxil.Op.Branch:
				if ( a.Length == 1 ) Edge( block, a[0], mask );
				else
				{
					var c = Get( a[2] );
					Edge( block, a[0], And( mask, c ) );
					Edge( block, a[1], And( mask, Not( c ) ) );
				}
				break;
			case Dxil.Op.Switch:
				var on = Get( a[0] );
				var rest = mask;
				for ( int k = 2; k < a.Length; k += 2 )
				{
					var hit = Map( on, Get( a[k] ), static ( x, y ) => Bits( Int( x ) == Int( y ) ? 1 : 0 ) );
					Edge( block, a[k + 1], And( mask, hit ) );
					rest = And( rest, Not( hit ) );
				}
				Edge( block, a[1], rest );
				break;
			case Dxil.Op.Call: result = Call( i.Code, a, mask ); break;
			case Dxil.Op.Memory: throw new NotSupportedException( "an array" );
		}
		if ( i.Result < 0 || result is null ) return;
		if ( result.Named ) result.Shared = true;
		result.Named = true;
		// Parts taken out more than once, or from more than one place, stay.
		if ( result.Parts is not null && (i.Op != Dxil.Op.Call || _plan.Repeated.Contains( i.Result )) ) foreach ( var part in result.Parts ) part.Shared = true;
		_values[i.Result] = result;
	}

	Value Binary( int code, Value a, Value b, bool isFloat )
	{
		if ( isFloat ) return code switch
		{
			0 => Add( a, b ),
			1 => Map<Minus>( a, b ),
			2 => Mul( a, b ),
			3 or 4 => Map<Over>( a, b ),
			_ => Map( a, b, static ( x, y ) => y == 0 ? 0 : x % y )
		};
		return code switch
		{
			0 => Map( a, b, static ( x, y ) => Bits( Int( x ) + Int( y ) ) ),
			1 => Map( a, b, static ( x, y ) => Bits( Int( x ) - Int( y ) ) ),
			2 => Map( a, b, static ( x, y ) => Bits( Int( x ) * Int( y ) ) ),
			3 => Map( a, b, static ( x, y ) => Int( y ) == 0 ? 0 : Bits( (int)((uint)Int( x ) / (uint)Int( y )) ) ),
			4 => Map( a, b, static ( x, y ) => Int( y ) is 0 or -1 ? 0 : Bits( Int( x ) / Int( y ) ) ),
			5 => Map( a, b, static ( x, y ) => Int( y ) == 0 ? 0 : Bits( (int)((uint)Int( x ) % (uint)Int( y )) ) ),
			6 => Map( a, b, static ( x, y ) => Int( y ) is 0 or -1 ? 0 : Bits( Int( x ) % Int( y ) ) ),
			7 => Map( a, b, static ( x, y ) => Bits( Int( x ) << Int( y ) ) ),
			8 => Map( a, b, static ( x, y ) => Bits( (int)((uint)Int( x ) >> Int( y )) ) ),
			9 => Map( a, b, static ( x, y ) => Bits( Int( x ) >> Int( y ) ) ),
			10 => And( a, b ),
			11 => Or( a, b ),
			_ => Map<Differ>( a, b )
		};
	}

	Value Compare( int code, Value a, Value b )
	{
		Func<float, float, float> f = code switch
		{
			1 or 9 => static ( x, y ) => Bits( x == y ? 1 : 0 ),
			2 or 10 => static ( x, y ) => Bits( x > y ? 1 : 0 ),
			3 or 11 => static ( x, y ) => Bits( x >= y ? 1 : 0 ),
			4 or 12 => static ( x, y ) => Bits( x < y ? 1 : 0 ),
			5 or 13 => static ( x, y ) => Bits( x <= y ? 1 : 0 ),
			6 or 14 => static ( x, y ) => Bits( x != y ? 1 : 0 ),
			32 => static ( x, y ) => Bits( Int( x ) == Int( y ) ? 1 : 0 ),
			33 => static ( x, y ) => Bits( Int( x ) != Int( y ) ? 1 : 0 ),
			34 => static ( x, y ) => Bits( (uint)Int( x ) > (uint)Int( y ) ? 1 : 0 ),
			35 => static ( x, y ) => Bits( (uint)Int( x ) >= (uint)Int( y ) ? 1 : 0 ),
			36 => static ( x, y ) => Bits( (uint)Int( x ) < (uint)Int( y ) ? 1 : 0 ),
			37 => static ( x, y ) => Bits( (uint)Int( x ) <= (uint)Int( y ) ? 1 : 0 ),
			38 => static ( x, y ) => Bits( Int( x ) > Int( y ) ? 1 : 0 ),
			39 => static ( x, y ) => Bits( Int( x ) >= Int( y ) ? 1 : 0 ),
			40 => static ( x, y ) => Bits( Int( x ) < Int( y ) ? 1 : 0 ),
			41 => static ( x, y ) => Bits( Int( x ) <= Int( y ) ? 1 : 0 ),
			_ => throw new NotSupportedException( $"comparison {code}" )
		};
		return Map( a, b, f );
	}

	Value Dot( int[] a, int n )
	{
		Value sum = null;
		for ( int k = 1; k <= n; k++ )
		{
			var product = Mul( Get( a[k] ), Get( a[k + n] ) );
			if ( sum is null ) { sum = product; continue; }
			var more = AddTo( product, sum );
			Give( sum );
			sum = more;
		}
		return sum;
	}

	/// <summary>Change to the next pixel across or down, the same for each pair.</summary>
	Value Derivative( Value v, bool down )
	{
		if ( v.Uniform ) return False;
		if ( (down ? v.Down : v.Across) is { } known ) return known;
		var r = Take();
		for ( int y = 0; y < _size; y++ )
			for ( int x = 0; x < _size; x++ )
			{
				int from = down ? (y & ~1) * _size + x : y * _size + (x & ~1);
				r[y * _size + x] = v.F[from + (down ? _size : 1)] - v.F[from];
			}
		var d = new Value { F = r };
		if ( down ) v.Down = d; else v.Across = d;
		return d;
	}

	static Value Kept( Value v ) { v.Shared = true; return v; }

	Value Call( int code, int[] a, Value mask )
	{
		switch ( code )
		{
			case 4:
				{
					var element = _shader.Inputs[IntOf( a[1] )];
					if ( element.System != 0 ) return Single( element.System == 9 ? Bits( 1 ) : 0 ); // facing the camera
					return new Value { F = Inputs.TryGetValue( element.Index, out var channels ) ? channels[IntOf( a[3] )] : [0], Shared = true };
				}
			case 5:
				{
					int o = IntOf( a[1] ) * 4 + IntOf( a[3] );
					var v = Get( a[4] );
					v.Shared = true;
					Outputs[o] = mask == True || Outputs[o] is null ? v.F : Pick( mask, v, new Value { F = Outputs[o] } ).F;
					return null;
				}
			case 6: return Map<Positive>( Get( a[1] ), False );
			case 7: return Map<Clamp>( Get( a[1] ), False );
			case 12: return Map( Get( a[1] ), static x => MathF.Cos( x ) );
			case 13: return Map( Get( a[1] ), static x => MathF.Sin( x ) );
			case 14: return Map( Get( a[1] ), static x => MathF.Tan( x ) );
			case 15: return Map( Get( a[1] ), static x => MathF.Acos( Math.Clamp( x, -1, 1 ) ) );
			case 16: return Map( Get( a[1] ), static x => MathF.Asin( Math.Clamp( x, -1, 1 ) ) );
			case 17: return Map( Get( a[1] ), static x => MathF.Atan( x ) );
			case 21: return Map( Get( a[1] ), static x => MathF.Pow( 2, x ) );
			case 22: return Map<Fraction>( Get( a[1] ), False );
			case 23: return Map( Get( a[1] ), static x => x > 0 ? MathF.Log2( x ) : -126 );
			case 24: return Map<Root>( Get( a[1] ), False );
			case 25: return Map( Get( a[1] ), static x => x > 0 ? 1 / MathF.Sqrt( x ) : 0 );
			case 26: return Map( Get( a[1] ), static x => MathF.Round( x ) );
			case 27: return Map<Down>( Get( a[1] ), False );
			case 28: return Map( Get( a[1] ), static x => MathF.Ceiling( x ) );
			case 29: return Map( Get( a[1] ), static x => MathF.Truncate( x ) );
			case 35: return Map<More>( Get( a[1] ), Get( a[2] ) );
			case 36: return Map<Less>( Get( a[1] ), Get( a[2] ) );
			case 37: return Map( Get( a[1] ), Get( a[2] ), static ( x, y ) => Bits( Math.Max( Int( x ), Int( y ) ) ) );
			case 38: return Map( Get( a[1] ), Get( a[2] ), static ( x, y ) => Bits( Math.Min( Int( x ), Int( y ) ) ) );
			case 46: return AddTo( Mul( Get( a[1] ), Get( a[2] ) ), Get( a[3] ) );
			case 54: return Dot( a, 2 );
			case 55: return Dot( a, 3 );
			case 56: return Dot( a, 4 );
			case 83 or 85: return Kept( Derivative( Get( a[1] ), false ) );
			case 84 or 86: return Kept( Derivative( Get( a[1] ), true ) );
			case 217: return new Value { F = [0], Resource = -1 - Int( Get( a[1] ).Parts is { } bind ? bind[0].F[0] : 0 ) };
			case 216: return Get( a[1] );
			case 218: return new Value { F = [0], Resource = Get( a[1] ).F[0] is var index ? Int( index ) : 0 };
			case 59:
				{
					var buffer = Get( a[1] ).Resource is int slot && Constants.TryGetValue( -1 - slot, out var data ) ? data : null;
					var register = Get( a[2] );
					var parts = new Value[4];
					for ( int c = 0; c < 4; c++ )
					{
						int k = c;
						parts[c] = Map( register, x => buffer is not null && Int( x ) * 4 + k is >= 0 and var o && o < buffer.Length ? buffer[o] : 0 );
					}
					return new Value { F = [0], Parts = parts };
				}
			case 60 or 61: return Sample( a, null );
			case 62: return Sample( a, Get( a[10] ) );
			case 63: return Sample( a, null );
			case 64 or 65: return new Value { F = [0], Parts = [Single( 1 ), Single( 1 ), Single( 1 ), Single( 1 ), Single( 0 )] }; // unshadowed
			case 66: return new Value { F = [0], Parts = [Single( 0 ), Single( 0 ), Single( 0 ), Single( 0 ), Single( 0 )] }; // the depth of what is behind: nothing near
			case 72:
				{
					var image = Find( a[1] );
					return new Value { F = [0], Parts = [Single( Bits( image?.Width ?? 1 ) ), Single( Bits( image?.Height ?? 1 ) ), Single( 0 ), Single( Bits( image?.Mips.Length ?? 1 ) )] };
				}
			case 81: return Single( 0 );
			case 82:
				{
					var gone = And( mask, Get( a[1] ) );
					if ( Never( gone ) ) return null;
					var all = Discarded is null ? gone : Or( new Value { F = Discarded }, gone );
					Discarded = all.F;
					return null;
				}
			default: throw new NotSupportedException( $"operation {code}" );
		}
	}

	Image Find( int handle ) => Get( handle ).Resource is int index && index >= 0 ? Texture( index ) : null;

	Value Sample( int[] a, Value level )
	{
		var image = Find( a[1] );
		if ( Stand is not null && Get( a[1] ).Resource is int number && IsNumber( a[4] ) ) image = Stand( number, Get( a[3] ).F[0], Get( a[4] ).F[0] );
		if ( image is null || !IsNumber( a[4] ) || IsNumber( a[5] ) )
			return new Value { F = [0], Parts = [Single( 0.5f ), Single( 0.5f ), Single( 0.5f ), Single( 1 ), Single( 0 )] };

		var u = Get( a[3] );
		var v = Get( a[4] );
		int n = u.Uniform && v.Uniform ? 1 : _count;
		int su = u.Uniform ? 0 : 1, sv = v.Uniform ? 0 : 1;
		var du = Derivative( u, false );
		var dv = Derivative( v, false );
		var eu = Derivative( u, true );
		var ev = Derivative( v, true );
		var r = new float[4][];
		for ( int c = 0; c < 4; c++ ) r[c] = n == 1 ? new float[1] : Take();
		Span<float> r0 = r[0], r1 = r[1], r2 = r[2], r3 = r[3];
		int sdu = du.Uniform ? 0 : 1, sdv = dv.Uniform ? 0 : 1, seu = eu.Uniform ? 0 : 1, sev = ev.Uniform ? 0 : 1;
		int mip = -1, w = 0, h = 0;
		float[] pixels = null;
		float lastAcross = -1, lastDown = -1;
		for ( int i = 0; i < n; i++ )
		{
			int next = mip;
			if ( level is not null ) next = (int)MathF.Round( level.F[level.Uniform ? 0 : i] );
			else
			{
				float across = MathF.Max( MathF.Abs( du.F[i * sdu] ), MathF.Abs( dv.F[i * sdv] ) );
				float down = MathF.Max( MathF.Abs( eu.F[i * seu] ), MathF.Abs( ev.F[i * sev] ) );
				if ( across != lastAcross || down != lastDown || mip < 0 )
				{
					(lastAcross, lastDown) = (across, down);
					// Coordinates that jump (a tile edge) would otherwise fall to the smallest mip: use the flatter direction.
					float texels = MathF.Max( across, down ) * image.Width;
					if ( across > 0.5f != down > 0.5f ) texels = MathF.Min( across, down ) * image.Width;
					if ( n == 1 ) texels = image.Width;
					next = texels <= 1 ? 0 : (int)(MathF.Log2( texels ) + 0.5f);
				}
			}
			next = Math.Clamp( next, 0, image.Mips.Length - 1 );
			if ( next != mip )
			{
				mip = next;
				w = Math.Max( 1, image.Width >> mip );
				h = Math.Max( 1, image.Height >> mip );
				pixels = image.Mips[mip];
			}
			float x = u.F[i * su], y = v.F[i * sv];
			if ( !float.IsFinite( x ) || !float.IsFinite( y ) ) x = y = 0;
			// Between -0.5 and the size less 0.5, so it wraps at most once.
			x = (x - MathF.Floor( x )) * w - 0.5f;
			y = (y - MathF.Floor( y )) * h - 0.5f;
			int x0 = x < 0 ? -1 : (int)x, y0 = y < 0 ? -1 : (int)y;
			float fx = x - x0, fy = y - y0, gx = 1 - fx, gy = 1 - fy;
			int x1 = x0 + 1 == w ? 0 : x0 + 1, y1 = y0 + 1 == h ? 0 : y0 + 1;
			if ( x0 < 0 ) x0 = w - 1;
			if ( y0 < 0 ) y0 = h - 1;
			var p00 = pixels.AsSpan( (y0 * w + x0) * 4, 4 );
			var p10 = pixels.AsSpan( (y0 * w + x1) * 4, 4 );
			var p01 = pixels.AsSpan( (y1 * w + x0) * 4, 4 );
			var p11 = pixels.AsSpan( (y1 * w + x1) * 4, 4 );
			r0[i] = (p00[0] * gx + p10[0] * fx) * gy + (p01[0] * gx + p11[0] * fx) * fy;
			r1[i] = (p00[1] * gx + p10[1] * fx) * gy + (p01[1] * gx + p11[1] * fx) * fy;
			r2[i] = (p00[2] * gx + p10[2] * fx) * gy + (p01[2] * gx + p11[2] * fx) * fy;
			r3[i] = (p00[3] * gx + p10[3] * fx) * gy + (p01[3] * gx + p11[3] * fx) * fy;
		}
		return new Value { F = [0], Parts = [new Value { F = r[0] }, new Value { F = r[1] }, new Value { F = r[2] }, new Value { F = r[3] }, Single( 0 )] };
	}

	/// <summary>False for the unused coordinates of a texture with fewer dimensions.</summary>
	bool IsNumber( int id ) => _values[id] is not null || _shader.Values[id] is not { Undefined: true };
}

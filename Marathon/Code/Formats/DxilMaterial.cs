using Vec4 = System.Numerics.Vector4;

namespace Marathon.Formats;

/// <summary>
/// The pixel stage of a material: its shader, the textures and constants that go with it, and a
/// small stack program that fills in the constants which change while the game runs.
///   0x278 shader, 0x298 program (bytes), 0x2A8 its constants (vec4), 0x2B8 textures and samplers,
///   0x2C8 the shader's constant buffer 0 (vec4), or 0x2E4 a tag that holds it when none of it ever changes.
/// </summary>
public sealed class DxilMaterial
{
	public uint Shader { get; }
	/// <summary>Constant buffer 0, four floats a register. Textures are kept as their slot number.</summary>
	public float[] Constants { get; }
	/// <summary>Operations of the program that weren't understood; their constants keep the stored value.</summary>
	public int Unknown { get; private set; }
	/// <summary>Constants the program takes from the running game (object colours, time and so on).</summary>
	public List<uint> Channels { get; } = new();

	/// <summary>Whether a machine is switched on: lights its lamps and its face.</summary>
	public const uint Power = 0xB72D3B7A;

	/// <summary>Number of the value every lamp of a map is multiplied by.</summary>
	const int LampsOn = 0x8F;

	/// <summary>How far something made of light has formed: a pattern eats it away below 1.</summary>
	public const uint Formed = 0xAB1B151B;

	readonly byte[] _d;
	readonly Dictionary<uint, float> _values;

	/// <param name="values">What the running game would set; everything else is 0, and the power is on.</param>
	/// <param name="read">Reads the data a tag stands for.</param>
	public DxilMaterial( byte[] d, Dictionary<uint, float> values = null, Func<uint, byte[]> read = null )
	{
		_d = d;
		_values = values;
		Shader = BitConverter.ToUInt32( d, 0x278 );
		var stored = Vectors( 0x2C8 );
		Constants = new float[Math.Max( stored.Length, 1 ) * 4];
		for ( int i = 0; i < stored.Length; i++ ) Store( i, stored[i] );
		if ( BitConverter.ToUInt32( d, 0x2E4 ) is not (0 or 0xFFFFFFFF) and var tag && read?.Invoke( tag ) is { Length: >= 16 } kept )
		{
			Constants = new float[kept.Length / 16 * 4];
			Buffer.BlockCopy( kept, 0, Constants, 0, Constants.Length * 4 );
		}
		var (count, start) = Field( 0x298 );
		try { Run( d.AsSpan( start, count ), Vectors( 0x2A8 ) ); }
		catch ( InvalidOperationException ) { Unknown++; }
	}

	(int Count, int Start) Field( int at )
	{
		long count = BitConverter.ToInt64( _d, at ), start = at + 8 + BitConverter.ToInt64( _d, at + 8 ) + 16;
		return count > 0 && count < 100000 && start > 0 && start < _d.Length ? ((int)count, (int)start) : (0, 0);
	}

	Vec4[] Vectors( int at )
	{
		var (count, start) = Field( at );
		var v = new Vec4[count];
		for ( int i = 0; i < count && start + i * 16 + 16 <= _d.Length; i++ )
			v[i] = new( BitConverter.ToSingle( _d, start + i * 16 ), BitConverter.ToSingle( _d, start + i * 16 + 4 ), BitConverter.ToSingle( _d, start + i * 16 + 8 ), BitConverter.ToSingle( _d, start + i * 16 + 12 ) );
		return v;
	}

	void Store( int register, Vec4 v )
	{
		if ( register * 4 + 4 > Constants.Length ) return;
		(Constants[register * 4], Constants[register * 4 + 1], Constants[register * 4 + 2], Constants[register * 4 + 3]) = (v.X, v.Y, v.Z, v.W);
	}

	internal static Vec4 Each( Vec4 a, Func<float, float> f ) => new( f( a.X ), f( a.Y ), f( a.Z ), f( a.W ) );
	internal static float At( Vec4 v, int i ) => i switch { 0 => v.X, 1 => v.Y, 2 => v.Z, _ => v.W };

	void Run( ReadOnlySpan<byte> code, Vec4[] constants )
	{
		var stack = new Stack<Vec4>();
		var temporary = new Dictionary<int, Vec4>();
		int resource = -1;
		Vec4 K( int i ) => i < constants.Length ? constants[i] : default;
		for ( int i = 0; i < code.Length; )
		{
			int op = code[i];
			int Short( ReadOnlySpan<byte> c ) => c[i + 1] | c[i + 2] << 8;
			switch ( op )
			{
				case 0x01 or 0x06: { var b = stack.Pop(); stack.Push( stack.Pop() + b ); i++; break; }
				case 0x02: { var b = stack.Pop(); stack.Push( stack.Pop() - b ); i++; break; }
				case 0x03 or 0x05: { var b = stack.Pop(); stack.Push( stack.Pop() * b ); i++; break; }
				case 0x04: { var b = stack.Pop(); var a = stack.Pop(); stack.Push( new( D( a.X, b.X ), D( a.Y, b.Y ), D( a.Z, b.Z ), D( a.W, b.W ) ) ); i++; break; }
				case 0x07: stack.Push( Each( stack.Pop(), x => x == 0 ? 1 : 0 ) ); i++; break;
				case 0x08: { var b = stack.Pop(); stack.Push( Vec4.Min( stack.Pop(), b ) ); i++; break; }
				case 0x09: { var b = stack.Pop(); stack.Push( Vec4.Max( stack.Pop(), b ) ); i++; break; }
				case 0x0A: { var b = stack.Pop(); var a = stack.Pop(); stack.Push( new( a.X < b.X ? 1 : 0, a.Y < b.Y ? 1 : 0, a.Z < b.Z ? 1 : 0, a.W < b.W ? 1 : 0 ) ); i++; break; }
				case 0x0B: { var b = stack.Pop(); stack.Push( new( Vec4.Dot( stack.Pop(), b ) ) ); i++; break; }
				case 0x0C: { var b = stack.Pop(); var a = stack.Pop(); stack.Push( new( a.X, b.X, b.Y, b.Z ) ); i++; break; }
				case 0x0D: { var b = stack.Pop(); var a = stack.Pop(); stack.Push( new( a.X, a.Y, b.X, b.Y ) ); i++; break; }
				case 0x0E: { var b = stack.Pop(); var a = stack.Pop(); stack.Push( new( a.X, a.Y, a.Z, b.X ) ); i++; break; }
				case 0x0F: { var c = stack.Pop(); var x = stack.Pop(); stack.Push( new Vec4( c.X ) * x * x * x + new Vec4( c.Y ) * x * x + new Vec4( c.Z ) * x + new Vec4( c.W ) ); i++; break; }
				case 0x13 or 0x14: { var t = stack.Pop(); if ( op == 0x14 ) t = Saturate( t ); var b = stack.Pop(); var a = stack.Pop(); stack.Push( a + (b - a) * t ); i++; break; }
				case 0x15: { var c = stack.Pop(); var b = stack.Pop(); stack.Push( stack.Pop() * b + c ); i++; break; }
				case 0x16: { var hi = stack.Pop(); var lo = stack.Pop(); stack.Push( Vec4.Clamp( stack.Pop(), lo, hi ) ); i++; break; }
				case 0x18: stack.Push( Vec4.Abs( stack.Pop() ) ); i++; break;
				case 0x19: stack.Push( Each( stack.Pop(), x => MathF.Sign( x ) ) ); i++; break;
				case 0x1A: stack.Push( Each( stack.Pop(), MathF.Floor ) ); i++; break;
				case 0x1B: stack.Push( Each( stack.Pop(), MathF.Ceiling ) ); i++; break;
				case 0x1C: stack.Push( Each( stack.Pop(), x => MathF.Round( x ) ) ); i++; break;
				case 0x1D: stack.Push( Each( stack.Pop(), x => x - MathF.Floor( x ) ) ); i++; break;
				case 0x1F: i++; break; // not known; only seen on values of the camera's, which are 0 here
				case 0x20: stack.Push( -stack.Pop() ); i++; break;
				case 0x21: stack.Push( Each( stack.Pop(), x => MathF.Sin( x * MathF.Tau ) ) ); i++; break;
				case 0x22: stack.Push( Each( stack.Pop(), x => MathF.Cos( x * MathF.Tau ) ) ); i++; break;
				case 0x28: stack.Push( new( stack.Pop().X ) ); i++; break;
				// Triangle wave, jitter, wander, random: they start from the middle, as time stands still here.
				case 0x2E or 0x2F or 0x30 or 0x31 or 0x32: stack.Pop(); stack.Push( new( 0.5f ) ); i++; break;
				case 0x29: { int m = code[i + 1]; var v = stack.Pop(); stack.Push( new( At( v, m >> 6 & 3 ), At( v, m >> 4 & 3 ), At( v, m >> 2 & 3 ), At( v, m & 3 ) ) ); i += 2; break; }
				case 0x2A: stack.Push( Saturate( stack.Pop() ) ); i++; break;
				case 0x42: stack.Push( K( Short( code ) ) ); i += 3; break;
				case 0x43: { int k = Short( code ); var t = stack.Pop(); stack.Push( K( k ) + (K( k + 1 ) - K( k )) * t ); i += 3; break; }
				case 0x45: stack.Push( new( Spline( stack.Pop().X, constants, Short( code ), 4 ) ) ); i += 3; break;
				case 0x46: stack.Push( new( Spline( stack.Pop().X, constants, Short( code ), 8 ) ) ); i += 3; break;
				case 0x47: { stack.Pop(); stack.Push( new( Spline( stack.Pop().X, constants, Short( code ), 8 ) ) ); i += 3; break; }
				case 0x48: stack.Push( Gradient( stack.Pop().X, constants, Short( code ), 4 ) ); i += 3; break;
				case 0x49: stack.Push( Gradient( stack.Pop().X, constants, Short( code ), 8 ) ); i += 3; break;
				case 0x51: { int r = code[i + 1] * 4; stack.Push( r + 4 > Constants.Length ? default : new( Constants[r], Constants[r + 1], Constants[r + 2], Constants[r + 3] ) ); i += 2; break; }
				case 0x57: stack.Push( temporary.GetValueOrDefault( code[i + 1] ) ); i += 2; break;
				case 0x58: temporary[code[i + 1]] = stack.Pop(); i += 2; break;
				case 0x68: stack.Push( new( 10 ) ); i += 4; break; // a texture's mip count
				case 0x69 or 0x6A: stack.Push( Vec4.One ); i += 4; break; // tiles of an animated texture
				case 0x4A or 0x4B: stack.Push( default ); i += 3; break; // from the frame or view
				case 0x4C: for ( int k = 0; k < 4; k++ ) stack.Push( default ); i += 3; break;
				case 0x4D: resource = -1; i += 3; break;
				case 0x53: Store( code[i + 1], stack.Pop() ); i += 2; break;
				case 0x55: for ( int k = 3; k >= 0; k-- ) Store( code[i + 1] + k, stack.Pop() ); i += 2; break;
				case 0x5A: Store( Short( code[1..] ), new( BitConverter.Int32BitsToSingle( resource < 0 ? 0xFFFFF : resource ), 0, 0, 0 ) ); i += 4; break;
				case 0x5E: i += 3; break;
				case 0x61: resource = Short( code ); i += 3; break;
				case 0x62: i += 3; break;
				case 0x63:
					{
						uint channel = BitConverter.ToUInt32( code[(i + 1)..] );
						Channels.Add( channel );
						stack.Push( new( _values is not null && _values.TryGetValue( channel, out float value ) ? value : channel is Power or Formed ? 1 : 0 ) );
						i += 5;
						break;
					}
				case 0x64 when Short( code ) == LampsOn: stack.Push( Vec4.One ); i += 3; break;
				case 0x64 or 0x65: Channels.Add( (uint)Short( code ) ); stack.Push( default ); i += 3; break;
				default: Unknown++; return;
			}
		}
	}

	internal static Vec4 Saturate( Vec4 v ) => Vec4.Clamp( v, Vec4.Zero, Vec4.One );

	/// <summary>Cubic pieces: four coefficient vectors and a vector of starts for every four pieces.</summary>
	internal static float Spline( float x, Vec4[] constants, int at, int pieces )
	{
		if ( at + pieces / 4 * 5 > constants.Length ) return 0;
		float result = 0;
		for ( int p = 0; p < pieces; p++ )
		{
			int k = at + p / 4 * 4, c = p & 3;
			float start = At( constants[at + pieces + p / 4], c );
			if ( p > 0 && x < start ) break;
			result = ((At( constants[k], c ) * x + At( constants[k + 1], c )) * x + At( constants[k + 2], c )) * x + At( constants[k + 3], c );
		}
		return result;
	}

	/// <summary>A colour ramp: the first colour, the change over each piece by channel, and the starts.</summary>
	internal static Vec4 Gradient( float x, Vec4[] constants, int at, int pieces )
	{
		int groups = pieces / 4;
		if ( at + 1 + groups * 5 > constants.Length ) return default;
		var color = constants[at];
		for ( int p = 0; p < pieces; p++ )
		{
			int g = p / 4, c = p & 3;
			float start = At( constants[at + 1 + groups * 4 + g], c );
			float end = p + 1 < pieces ? At( constants[at + 1 + groups * 4 + (p + 1) / 4], p + 1 & 3 ) : 1;
			float t = end > start ? Math.Clamp( (x - start) / (end - start), 0, 1 ) : x >= start ? 1 : 0;
			color += new Vec4( At( constants[at + 1 + g], c ), At( constants[at + 1 + groups + g], c ), At( constants[at + 1 + groups * 2 + g], c ), At( constants[at + 1 + groups * 3 + g], c ) ) * t;
		}
		return color;
	}

	static float D( float a, float b ) => b == 0 ? 0 : a / b;
}

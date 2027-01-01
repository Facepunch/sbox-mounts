using System;
using System.Buffers.Binary;
using Prey.Formats;
using Prey.Textures;

namespace Prey.Maps;

using Matrix4x4 = System.Numerics.Matrix4x4;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

/// <summary>
/// What's in the sky around the station, as pictures: made of the game's own textures and its list of stars, and placed the way its code
/// does. All directions here are in the game's axes, and as they are when a map begins. As time goes on everything but the Moon goes
/// around the station.
/// </summary>
internal static class SkyPictures
{
	/// <summary>The settings that the game has for its sky, in degrees: Libs/Sky/ArkSpaceSettings.xml.</summary>
	static readonly Vector3 SunAngles = new( 170, 0, 30 ), StarAngles = new( 10, 0, 0 ), EarthFromSun = new( -14, 0, -15 ), MoonAngles = new( -15, 35, 45 );

	/// <summary>How the Earth leans.</summary>
	public const float EarthTilt = 15;

	/// <summary>How large they are to the eye, from their middle to their edge in degrees. Each is as far off as the game has it, plus its own size.</summary>
	public static readonly float EarthSize = Degrees( MathF.Asin( 6373.854f * 4.5f / (6373 + 200000) ) ), MoonSize = Degrees( MathF.Asin( 1738.766f * 0.85f / (1737 + 2000) ) );

	/// <summary>Degrees that the sky turns in a second: once around takes sixteen minutes.</summary>
	public const float Turning = 360 * 0.025f / 24;

	public static readonly Vector3 Sun = SunAt(), Moon = Vector3.TransformNormal( Vector3.UnitY, Turn( MoonAngles ) );
	static readonly Matrix4x4 bySun = BySun( Sun );
	public static readonly Vector3 Earth = Vector3.TransformNormal( Vector3.TransformNormal( Vector3.UnitY, Turn( EarthFromSun ) ), bySun );

	const string Clouds = "objects/sky/earth_clouds_diff.dds", Ground = "objects/sky/earth_diff.dds", Cities = "objects/sky/earth_dark_diff.dds";
	const string MilkyWay = "objects/sky/milky_way_a_diff.dds", MoonFolder = "objects/environment/props/space/moon_a/";

	static float Degrees( float radians ) => radians * 180 / MathF.PI;
	static float Radians( float degrees ) => degrees * MathF.PI / 180;

	/// <summary>Around X first, then Y, then Z.</summary>
	static Matrix4x4 Turn( Vector3 degrees ) => Matrix4x4.CreateRotationX( Radians( degrees.X ) ) * Matrix4x4.CreateRotationY( Radians( degrees.Y ) ) * Matrix4x4.CreateRotationZ( Radians( degrees.Z ) );

	/// <summary>Its last angle is how high it stands, and its first where it begins on its way around.</summary>
	static Vector3 SunAt()
	{
		float high = Radians( SunAngles.Z ), around = Radians( 180 - SunAngles.X );
		return new Vector3( MathF.Cos( high ) * MathF.Sin( around ), MathF.Cos( high ) * MathF.Cos( around ), MathF.Sin( high ) );
	}

	/// <summary>Axes with the sun straight ahead along Y.</summary>
	static Matrix4x4 BySun( Vector3 sun )
	{
		var right = Vector3.Normalize( Vector3.Cross( sun, Vector3.UnitZ ) );
		var up = Vector3.Cross( right, sun );
		return new Matrix4x4( right.X, right.Y, right.Z, 0, sun.X, sun.Y, sun.Z, 0, up.X, up.Y, up.Z, 0, 0, 0, 0, 1 );
	}

	static float ToLight( float x ) => x <= 0.04045f ? x / 12.92f : MathF.Pow( (x + 0.055f) / 1.055f, 2.4f );
	static float ToScreen( float light ) => light <= 0.0031308f ? light * 12.92f : 1.055f * MathF.Pow( light, 1 / 2.4f ) - 0.055f;
	static byte ToByte( float light ) => (byte)Math.Clamp( ToScreen( light ) * 255 + 0.5f, 0, 255 );
	static float Smooth( float from, float to, float x )
	{
		x = Math.Clamp( (x - from) / (to - from), 0, 1 );
		return x * x * (3 - 2 * x);
	}

	/// <summary>A picture that can be looked up between its pixels, as light.</summary>
	internal sealed class Lookup
	{
		static readonly float[] light = MakeLight();
		readonly Pixels pixels;

		Lookup( Pixels pixels ) => this.pixels = pixels;

		public static Lookup Read( Func<string, byte[]> read, string path, int size ) => Pixels.From( DdsFile.Read( read, path, size ) ) is { } pixels ? new Lookup( pixels ) : null;

		static float[] MakeLight()
		{
			var table = new float[256];
			for ( int i = 0; i < 256; i++ )
				table[i] = ToLight( i / 255f );
			return table;
		}

		Vector4 At( int x, int y )
		{
			x = (x % pixels.Width + pixels.Width) % pixels.Width;
			int at = (Math.Clamp( y, 0, pixels.Height - 1 ) * pixels.Width + x) * 4;
			var data = pixels.Data;
			return new Vector4( light[data[at]], light[data[at + 1]], light[data[at + 2]], data[at + 3] / 255f );
		}

		public Vector4 Sample( float u, float v )
		{
			float x = u * pixels.Width - 0.5f, y = v * pixels.Height - 0.5f;
			int x0 = (int)MathF.Floor( x ), y0 = (int)MathF.Floor( y );
			return Vector4.Lerp( Vector4.Lerp( At( x0, y0 ), At( x0 + 1, y0 ), x - x0 ), Vector4.Lerp( At( x0, y0 + 1 ), At( x0 + 1, y0 + 1 ), x - x0 ), y - y0 );
		}
	}

	/// <summary>Where a side of a cube's picture looks, in the axes that s&amp;box has.</summary>
	static Vector3 Way( int side, float x, float y ) => side switch
	{
		0 => new Vector3( 1, -y, -x ),
		1 => new Vector3( -1, -y, x ),
		2 => new Vector3( x, 1, y ),
		3 => new Vector3( x, -1, -y ),
		4 => new Vector3( x, -y, 1 ),
		_ => new Vector3( -x, -y, -1 ),
	};

	/// <summary>The Milky Way, for all sides of the sky. Null if it isn't there.</summary>
	public static Lookup ReadMilkyWay( Func<string, byte[]> read ) => Lookup.Read( read, MilkyWay, 4096 );

	const float PlainBelow = 0.0012f;

	/// <summary>One of the six sides of the sky, by s&amp;box's axes: the stars that the game draws, where they are in the real one, and the Milky Way.</summary>
	public static byte[] Stars( Func<string, byte[]> read, Lookup milky, int side, int size )
	{
		var light = new Vector3[size * size];
		var toSky = Turn( StarAngles ) * bySun;
		// The Milky Way is painted on a band that goes around with the stars
		var toStars = Matrix4x4.Transpose( toSky );
		for ( int i = 0; i < light.Length; i++ )
		{
			light[i] = Vector3.Zero;
			if ( milky is null )
				continue;
			var way = Way( side, (i % size + 0.5f) / size * 2 - 1, (i / size + 0.5f) / size * 2 - 1 );
			var from = Vector3.TransformNormal( new Vector3( -way.Y, way.X, way.Z ), toStars );
			float slope = from.Z / MathF.Sqrt( from.X * from.X + from.Y * from.Y );
			// As high as the band is there, which bulges
			float high = MathF.Abs( slope ) * 1.55f;
			high /= 1 + 0.095f * high;
			if ( high >= 1 )
				continue;
			float around = Degrees( MathF.Atan2( from.Y, from.X ) );
			if ( around < -162 )
				around += 360;
			var its = milky.Sample( 0.5f + (around - 18) / 396, 0.5f - 0.5f * MathF.Sign( slope ) * high );
			// The game's picture is blotched with green and purple where it's darkest, which nobody sees there
			var color = new Vector3( its.X, its.Y, its.Z );
			float grey = (color.X + color.Y + color.Z) / 3;
			color = Vector3.Lerp( new Vector3( 0.88f, 0.95f, 1.17f ) * grey, color, Smooth( PlainBelow, PlainBelow * 5, grey ) );
			light[i] += color * 0.7f * Smooth( 1, 0.75f, high );
		}

		if ( read( "libs/sky/stars.dat" ) is { Length: > 12 } list && BinaryPrimitives.ReadUInt32LittleEndian( list ) == 0x52415453 )
		{
			// Only the brightest seventh of them are drawn. They're in order
			int count = (int)((list.Length - 12) / 12 * 0.14f);
			for ( int i = 0; i < count; i++ )
			{
				int at = 12 + i * 12;
				float across = BinaryPrimitives.ReadSingleLittleEndian( list.AsSpan( at ) ) * MathF.PI / 12, up = Radians( BinaryPrimitives.ReadSingleLittleEndian( list.AsSpan( at + 4 ) ) );
				var its = Vector3.TransformNormal( new Vector3( -MathF.Cos( up ) * MathF.Sin( across ), MathF.Cos( up ) * MathF.Cos( across ), MathF.Sin( up ) ), toSky );
				// How much brighter each is than the next is evened out some: a screen can't show it all
				float bright = MathF.Pow( 10, (list[at + 11] / 255f - 1) * 7.94f * 0.4f * 0.55f ) * 4.5f;
				var color = new Vector3( ToLight( list[at + 8] / 255f ), ToLight( list[at + 9] / 255f ), ToLight( list[at + 10] / 255f ) );
				Dot( light, side, size, new Vector3( its.Y, -its.X, its.Z ), Vector3.Lerp( color, Vector3.One, 0.3f ) * bright, bright );
			}
		}

		var face = new byte[size * size * 4];
		uint seed = 2463534242;
		for ( int i = 0; i < light.Length; i++ )
		{
			// So little light would come in steps that can be seen, if it wasn't for some noise
			seed ^= seed << 13;
			seed ^= seed >> 17;
			seed ^= seed << 5;
			float noise = seed / 4294967296f - 0.5f;
			byte Step( float x ) => x <= 0 ? (byte)0 : (byte)Math.Clamp( ToScreen( x ) * 255 + 0.5f + noise, 0, 255 );
			(face[i * 4], face[i * 4 + 1], face[i * 4 + 2], face[i * 4 + 3]) = (Step( light[i].X ), Step( light[i].Y ), Step( light[i].Z ), 255);
		}
		return face;
	}

	/// <summary>One star, soft at its edge so that where it lies between the pixels doesn't show.</summary>
	static void Dot( Vector3[] light, int wanted, int size, Vector3 way, Vector3 color, float bright )
	{
		float ax = MathF.Abs( way.X ), ay = MathF.Abs( way.Y ), az = MathF.Abs( way.Z );
		int side;
		float x, y;
		if ( ax >= ay && ax >= az )
			(side, x, y) = way.X > 0 ? (0, -way.Z / ax, -way.Y / ax) : (1, way.Z / ax, -way.Y / ax);
		else if ( ay >= az )
			(side, x, y) = way.Y > 0 ? (2, way.X / ay, way.Z / ay) : (3, way.X / ay, -way.Z / ay);
		else
			(side, x, y) = way.Z > 0 ? (4, way.X / az, -way.Y / az) : (5, -way.X / az, -way.Y / az);
		if ( side != wanted )
			return;
		x = (x + 1) * size / 2 - 0.5f;
		y = (y + 1) * size / 2 - 0.5f;
		// The brightest are a little larger
		float wide = (0.55f + 0.35f * MathF.Min( MathF.Sqrt( bright ), 1.6f )) * size / 1536;
		wide = MathF.Max( wide, 0.5f );
		int reach = (int)MathF.Ceiling( wide * 2.6f );
		for ( int py = (int)y - reach; py <= (int)y + reach + 1; py++ )
		{
			for ( int px = (int)x - reach; px <= (int)x + reach + 1; px++ )
			{
				if ( px < 0 || py < 0 || px >= size || py >= size )
					continue;
				float off = ((px - x) * (px - x) + (py - y) * (py - y)) / (wide * wide);
				light[py * size + px] += color * MathF.Exp( -off );
			}
		}
	}

	/// <summary>The Earth as it is in the light, with its clouds. Around it goes once from left to right, and from pole to pole down.</summary>
	public static Pixels EarthGround( Func<string, byte[]> read )
	{
		if ( Lookup.Read( read, Ground, 1024 ) is not { } ground )
			return null;
		var clouds = Lookup.Read( read, Clouds, 1024 );
		return Paint( 1024, 512, ( u, v ) =>
		{
			var its = ground.Sample( u, v );
			var color = new Vector3( its.X, its.Y, its.Z ) * 0.9f;
			if ( clouds?.Sample( u, v ) is { } cloud )
				color = Vector3.Lerp( color, new Vector3( cloud.X, cloud.Y, cloud.Z ), Math.Clamp( cloud.W, 0, 1 ) );
			return new Vector4( color, 1 );
		} );
	}

	/// <summary>The lights of its cities, which are seen where it's night. Clouds hide some of them.</summary>
	public static Pixels EarthCities( Func<string, byte[]> read )
	{
		if ( Lookup.Read( read, Cities, 1024 ) is not { } cities )
			return null;
		var clouds = Lookup.Read( read, Clouds, 1024 );
		return Paint( 1024, 512, ( u, v ) =>
		{
			var its = cities.Sample( u, v ) * (1 - 0.7f * Math.Clamp( clouds?.Sample( u, v ).W ?? 0, 0, 1 ));
			return new Vector4( its.X, its.Y, its.Z, 1 );
		} );
	}

	/// <summary>How much wider the veil is than the Earth, for its air.</summary>
	public const float VeilSize = 1.12f;

	/// <summary>
	/// What lies over the Earth as it's seen from the station: its night, which hides it, and the light in its air. That's always the same,
	/// as the Earth and the Sun go around the sky together.
	/// </summary>
	public static Pixels EarthVeil( int size )
	{
		var right = Vector3.Normalize( Vector3.Cross( Earth, Vector3.UnitZ ) );
		var up = Vector3.Cross( right, Earth );
		var sun = new Vector3( Vector3.Dot( Sun, right ), Vector3.Dot( Sun, up ), -Vector3.Dot( Sun, Earth ) );
		var blue = new Vector3( 0.18f, 0.44f, 1f );
		return Paint( size, size, ( u, v ) =>
		{
			float x = (u * 2 - 1) * VeilSize, y = (1 - v * 2) * VeilSize, off = MathF.Sqrt( x * x + y * y );
			var normal = off < 1 ? new Vector3( x, y, MathF.Sqrt( 1 - off * off ) ) : new Vector3( x, y, 0 ) / off;
			float facing = Vector3.Dot( normal, sun );
			// The air is lit a while past where the ground still is, and shines the most where it's looked through along its edge
			float lit = Smooth( -0.30f, 0.45f, facing ), rim = off < 1 ? MathF.Pow( 1 - normal.Z, 3 ) : MathF.Exp( -(off - 1) / 0.016f );
			var air = (blue * ((off < 1 ? 0.10f : 0) + 1.9f * rim) + Vector3.One * 0.9f * rim * lit * lit) * lit + blue * 0.012f * rim;
			float ground = off < 1 ? Smooth( -0.06f, 0.35f, facing ) : 0;
			float hides = off < 1 ? 1 - 0.95f * ground : MathF.Max( air.X, MathF.Max( air.Y, air.Z ) );
			hides = Math.Clamp( hides, 0, 1 );
			return hides <= 0.002f ? new Vector4( blue, 0 ) : new Vector4( Vector3.Min( air / hides, Vector3.One ), hides );
		} );
	}

	/// <summary>
	/// Half of the Moon in the light of the Sun: that always falls on the same side of it, as it turns the way the Sun goes. Its picture is
	/// flattened from a pole so that its edge is a circle.
	/// </summary>
	public static Pixels MoonHalf( Func<string, byte[]> read, bool top, int size )
	{
		if ( Lookup.Read( read, MoonFolder + (top ? "moon_top_diff.dds" : "moon_a_bottom_diff.dds"), size ) is not { } color )
			return null;
		var bumps = DdsFile.Read( read, MoonFolder + (top ? "moon_top_ddna.dds" : "moon_a_bottom_ddna.dds"), size ) is { Format: DdsFile.Packing.Bc5 or DdsFile.Packing.Bc5Signed } its ? Pixels.Surface( its, null, 0 ) : null;
		var lights = top ? null : Lookup.Read( read, MoonFolder + "moon_a_bottom_lights_emi.dds", size );
		var tint = new Vector3( 0.4397f, 0.5457f, 0.9473f );
		var sun = new Vector3( 0.88f, 0.76f, 0.58f ) * 3.2f;
		return Paint( size, size, ( u, v ) =>
		{
			var normal = OnMoon( u, v, top );
			const float step = 0.002f;
			var across = Vector3.Normalize( OnMoon( u + step, v, top ) - OnMoon( u - step, v, top ) );
			var down = Vector3.Normalize( OnMoon( u, v + step, top ) - OnMoon( u, v - step, top ) );
			float plain = Vector3.Dot( normal, Sun );
			var bent = normal;
			if ( bumps is not null )
			{
				int at = (Math.Clamp( (int)(v * bumps.Height), 0, bumps.Height - 1 ) * bumps.Width + Math.Clamp( (int)(u * bumps.Width), 0, bumps.Width - 1 )) * 4;
				bent = Vector3.Normalize( across * (bumps.Data[at] / 127.5f - 1) + down * (bumps.Data[at + 1] / 127.5f - 1) + normal * (bumps.Data[at + 2] / 127.5f - 1) );
			}
			float lit = Math.Clamp( Vector3.Dot( bent, Sun ), 0, 1 ) * Smooth( -0.05f, 0.1f, plain );
			var ground = color.Sample( u, v );
			var result = new Vector3( ground.X, ground.Y, ground.Z ) * tint * (sun * lit + new Vector3( 0.02f + 0.02f * Math.Clamp( -plain, 0, 1 ) ));
			if ( lights?.Sample( u, v ) is { } glow )
				result += new Vector3( glow.X, glow.Y, glow.Z ) * 0.4f * Math.Clamp( -plain, 0, 1 );
			return new Vector4( result, 1 );
		} );
	}

	/// <summary>Which way a spot on the picture of a half of the Moon lies from its middle.</summary>
	public static Vector3 OnMoon( float u, float v, bool top )
	{
		float x = 1 - u * 2, y = v * 2 - 1, off = x * x + y * y;
		return new Vector3( 2 * x, 2 * y, (1 - off) * (top ? 1 : -1) ) / (1 + off);
	}

	/// <summary>The Sun, which is added to what's behind it. It's this many degrees from its middle to the picture's edge.</summary>
	public const float GlareSize = 22;

	public static Pixels SunGlare( int size ) => Paint( size, size, ( u, v ) =>
	{
		float x = u * 2 - 1, y = 1 - v * 2, off = MathF.Sqrt( x * x + y * y ) * GlareSize, turned = MathF.Atan2( y, x );
		float disc = Smooth( 1.15f, 0.85f, off );
		float glow = 0.55f * MathF.Exp( -off / 0.9f ) + 0.10f * MathF.Exp( -off / 3.6f );
		// Rays, as a lens gives it
		float rays = MathF.Pow( MathF.Abs( MathF.Cos( turned * 3 ) ), 90 ) * 0.16f + MathF.Pow( MathF.Abs( MathF.Cos( turned * 3 + 0.5f ) ), 200 ) * 0.07f;
		glow += rays * MathF.Exp( -off / 4.5f );
		glow *= Smooth( GlareSize, GlareSize * 0.45f, off );
		var color = new Vector3( 1, 0.86f, 0.66f ) * glow + Vector3.One * disc;
		return new Vector4( color, 1 );
	} );

	static Pixels Paint( int width, int height, Func<float, float, Vector4> color )
	{
		var result = new Pixels( width, height );
		for ( int i = 0; i < width * height; i++ )
		{
			var its = color( (i % width + 0.5f) / width, (i / width + 0.5f) / height );
			(result.Data[i * 4], result.Data[i * 4 + 1], result.Data[i * 4 + 2], result.Data[i * 4 + 3]) = (ToByte( its.X ), ToByte( its.Y ), ToByte( its.Z ), (byte)(Math.Clamp( its.W, 0, 1 ) * 255 + 0.5f));
		}
		return result;
	}
}

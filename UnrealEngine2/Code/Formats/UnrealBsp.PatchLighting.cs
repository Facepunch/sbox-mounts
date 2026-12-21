using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine2.Formats;

internal sealed partial class UnrealBsp
{
	// Multiplayer levels keep the shadow masks for individual lights instead of cooked DXT pages.
	sealed class PatchLighting( UnrealBsp bsp, UnrealPackage package, int[] zones )
	{
		const int PageSize = 512;
		readonly Dictionary<int, Light> lights = new();
		readonly Dictionary<int, Color> ambient = new();

		readonly record struct Light( Vector3 Position, Color Color, float Radius, Vector3 SunDirection );

		public LightmapAtlas Build( ExportReader reader, long[] offsets, int[] indices )
		{
			var pixels = new byte[PageSize * PageSize * 4];
			foreach ( int index in indices )
			{
				if ( (uint)index >= offsets.Length ) throw new InvalidDataException( "Invalid lightmap patch index." );
				reader.BaseStream.Position = offsets[index];
				reader.ReadIndex(); // Atlas.
				int surface = reader.ReadIndex(), zone = reader.ReadIndex();
				int left = reader.ReadIndex(), top = reader.ReadIndex(), width = reader.ReadIndex(), height = reader.ReadIndex();
				if ( left < 0 || top < 0 || width < 0 || height < 0 || width > PageSize - left || height > PageSize - top )
					throw new InvalidDataException( "Lightmap patch lies outside its atlas." );
				reader.Skip( 64 ); // World-to-lightmap matrix.
				var origin = reader.ReadVector();
				var u = reader.ReadVector();
				var v = reader.ReadVector();
				var face = bsp.Surfaces[surface];
				var normal = bsp.Vectors[face.Normal];
				var color = GetAmbient( reader.BaseStream, zone ) * 0.5f;
				for ( int y = 0; y < height; y++ )
				for ( int x = 0; x < width; x++ )
				{
					int dst = ((top + y) * PageSize + left + x) * 4;
					pixels[dst] = ToByte( color.r );
					pixels[dst + 1] = ToByte( color.g );
					pixels[dst + 2] = ToByte( color.b );
					pixels[dst + 3] = 255;
				}

				int count = reader.ReadIndex();
				for ( int i = 0; i < count; i++ )
					AddLight( reader, pixels, left, top, width, height, origin, u, v, normal, (face.Flags & 0x100) != 0 );
			}
			return new LightmapAtlas( PageSize, PageSize, default, default ) { Generated = pixels };
		}

		void AddLight( ExportReader reader, byte[] pixels, int left, int top, int width, int height, Vector3 origin, Vector3 u, Vector3 v, Vector3 normal, bool twoSided )
		{
			int actor = reader.ReadIndex();
			var mask = reader.ReadBlock( 1 );
			int w = reader.ReadInt32(), h = reader.ReadInt32(), stride = reader.ReadInt32();
			int x0 = reader.ReadInt32(), y0 = reader.ReadInt32();
			reader.Skip( 8 ); // Inclusive end of mask.
			if ( actor <= 0 || mask.Length == 0 ) return;
			if ( x0 < 0 || y0 < 0 || w < 0 || h < 0 || w > width - x0 || h > height - y0
				|| stride != (w + 7L) / 8 || (long)stride * h != mask.Length )
				throw new InvalidDataException( "Invalid BSP light mask bounds." );

			var light = GetLight( reader.BaseStream, actor );
			float sun = -Vector3.Dot( light.SunDirection, normal );
			if ( twoSided ) sun = MathF.Abs( sun );
			float planeDistance = MathF.Abs( Vector3.Dot( light.Position - origin, normal ) );
			for ( int y = 0; y < h; y++ )
			{
				var position = origin + (x0 + 0.5f) * u + (y0 + y + 0.5f) * v;
				for ( int x = 0; x < w; x++, position += u )
				{
					float visibility = Shadow( x, y );
					if ( visibility == 0 ) continue;
					float power = Math.Max( 0, sun );
					if ( light.SunDirection == Vector3.Zero )
					{
						float distance = Math.Max( (light.Position - position).Length, 0.001f );
						float t = distance / light.Radius;
						if ( t >= 1 ) continue;
						power = planeDistance / distance * (1 - t * t * (3 - 2 * t));
					}
					power *= visibility;
					int dst = ((top + y0 + y) * PageSize + left + x0 + x) * 4;
					pixels[dst] = (byte)Math.Min( 255, pixels[dst] + ToByte( light.Color.r * power ) );
					pixels[dst + 1] = (byte)Math.Min( 255, pixels[dst + 1] + ToByte( light.Color.g * power ) );
					pixels[dst + 2] = (byte)Math.Min( 255, pixels[dst + 2] + ToByte( light.Color.b * power ) );
				}
			}

			// Retail softens each one-bit mask with a three-by-three filter before attenuation.
			float Shadow( int x, int y )
			{
				int prev = Math.Max( 0, y - 1 ) * stride, row = y * stride, next = Math.Min( h - 1, y + 1 ) * stride;
				int a = Math.Max( 0, x - 1 ), b = Math.Min( w - 1, x + 1 );
				int corners = Bit( prev, a ) + Bit( prev, b ) + Bit( next, a ) + Bit( next, b );
				int edges = Bit( prev, x ) + Bit( next, x ) + Bit( row, a ) + Bit( row, b );
				return (3 * corners + 5 * edges + 8 * Bit( row, x )) / 40f;
			}

			int Bit( int row, int x ) => (mask[row + (x >> 3)] >> (x & 7)) & 1;
		}

		Color GetAmbient( Stream stream, int zone )
		{
			if ( (uint)zone >= zones.Length || zones[zone] <= 0 ) return Color.Black;
			if ( ambient.TryGetValue( zone, out var color ) ) return color;
			long pos = stream.Position;
			color = new UnrealZone( stream, package, package.Exports[zones[zone] - 1] ).Ambient;
			stream.Position = pos;
			return ambient[zone] = color;
		}

		Light GetLight( Stream stream, int id )
		{
			if ( lights.TryGetValue( id, out var light ) ) return light;
			long pos = stream.Position;
			var data = new UnrealLight { Saturation = 255, Brightness = 64, Radius = 64 };
			bool sun = package.ClassName( package.Exports[id - 1] ) == "Sunlight";
			var placed = new UnrealPlacedActor( stream, package, package.Exports[id - 1], readExtra: ( r, tag ) =>
			{
				switch ( tag.Name )
				{
					case "LightHue": data.Hue = r.ReadByte(); break;
					case "LightSaturation": data.Saturation = r.ReadByte(); break;
					case "LightBrightness": data.Brightness = r.ReadSingle(); break;
					case "LightRadius": data.Radius = r.ReadSingle(); break;
					case "LightEffect": sun = r.ReadByte() == 20; break;
				}
			} );
			stream.Position = pos;
			var direction = placed.Rotation.Forward;
			return lights[id] = new Light( placed.Location, data.Tint * (data.Brightness / 255f), UnrealLight.WorldRadius( data.Radius ),
				sun ? new Vector3( direction.x, -direction.y, direction.z ) : Vector3.Zero );
		}

		static byte ToByte( float value ) => (byte)Math.Clamp( (int)(value * 255 + 0.5f), 0, 255 );
	}
}

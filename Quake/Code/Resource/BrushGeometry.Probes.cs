using System;
using System.Buffers.Binary;

namespace Quake;

internal sealed partial class BrushGeometry
{
	private static bool HasColoredLighting( BSP.File file, byte[] lit ) => lit is { Length: >= 8 }
		&& lit.AsSpan( 0, 4 ).SequenceEqual( "QLIT"u8 ) && BinaryPrimitives.ReadInt32LittleEndian( lit.AsSpan( 4 ) ) == 1
		&& lit.LongLength >= 8L + 3L * file.LightmapData.Length;

	private void AddLightProbes( GameObject world, BSP.File file, byte[] lit )
	{
		var model = file.Models[0];
		var bounds = new BBox( model.Mins, model.Maxs ).Grow( 1 );
		if ( !bounds.Size.IsFinite || bounds.Size.x <= 0 || bounds.Size.y <= 0 || bounds.Size.z <= 0 ) return;
		bool fullbright = file.LightmapData.Length == 0;
		int Count( float size ) => fullbright ? 1 : (int)Math.Clamp( MathF.Ceiling( size / 64 ), 1, 48 );
		var grid = new Vector3Int( Count( bounds.Size.x ), Count( bounds.Size.y ), Count( bounds.Size.z ) );
		var step = bounds.Size / new Vector3( grid.x, grid.y, grid.z );
		var rgb = new byte[grid.x * grid.y * grid.z * 3];
		bool colored = HasColoredLighting( file, lit );
		var layers = new List<ModelLighting.Sample>[grid.z];

		Sandbox.Utility.Parallel.For( 0, grid.z, z =>
		{
			List<ModelLighting.Sample> slice = layers[z] = [];
			for ( int y = 0; y < grid.y; ++y )
			for ( int x = 0; x < grid.x; ++x )
			{
				var p = bounds.Mins + step * new Vector3( x + .5f, y + .5f, z + .5f );
				int dst = 3 * (x + grid.x * (y + grid.y * z));
				if ( fullbright ) { rgb.AsSpan( dst, 3 ).Fill( 255 ); continue; }
				var (id, texel) = Trace( (int)model.HeadNode0, p, p.WithZ( bounds.Mins.z ), 0 );
				if ( id < 0 ) continue;
				var face = file.Faces[id];
				int stride = (int)Surfaces[id].size.x * (int)Surfaces[id].size.y;
				for ( int slot = 0; slot < 4; slot++, texel += stride )
				{
					byte style = face.Style( slot );
					if ( style == 255 || (uint)texel >= file.LightmapData.Length ) break;
					byte r = colored ? lit[8 + texel * 3] : file.LightmapData[texel];
					byte g = colored ? lit[9 + texel * 3] : r;
					byte b = colored ? lit[10 + texel * 3] : r;
					if ( style == 0 )
					{
						rgb[dst] = r;
						rgb[dst + 1] = g;
						rgb[dst + 2] = b;
					}
					else if ( (r | g | b) != 0 )
						slice.Add( new( dst / 3, style, r, g, b ) );
				}
			}
		} );

		var lighting = world.AddComponent<ModelLighting>();
		lighting.Bounds = bounds;
		lighting.Grid = grid;
		lighting.Probes.Samples = rgb;
		lighting.Probes.Layers = layers.SelectMany( slice => slice ).ToArray();

		// Walk the BSP front to back along the vertical segment, stopping at the first lightmapped face.
		(int Face, int Texel) Trace( int index, Vector3 start, Vector3 end, int depth )
		{
			for ( ; (uint)index < file.Branches.Length && depth <= 256; depth++ )
			{
				var node = file.Branches[index];
				if ( (uint)node.Plane >= file.Planes.Length ) return (-1, -1);
				var plane = file.Planes[node.Plane];
				float a = Vector3.Dot( start, plane.Normal ) - plane.Distance;
				int first = a < 0 ? node.Back : node.Front;
				float b = plane.Normal.z == 0 ? a : Vector3.Dot( end, plane.Normal ) - plane.Distance;
				if ( (a < 0) == (b < 0) )
				{
					index = first;
					continue;
				}
				var hit = start + (end - start) * (a / (a - b));
				var sample = Trace( first, start, hit, depth + 1 );
				if ( sample.Face >= 0 ) return sample;
				for ( int i = 0; i < node.FaceCount; i++ )
				{
					int id = node.FirstFace + i;
					if ( (uint)id >= file.Faces.Length ) break;
					var face = file.Faces[id];
					var info = file.TexInfos[face.TextureInfo];
					if ( (info.Flags & 1) != 0 || face.LightmapOffset < 0 ) continue;
					var surface = Surfaces[id];
					float u = Vector3.Dot( info.S, hit ) + info.OffsetS - surface.umin;
					float v = Vector3.Dot( info.T, hit ) + info.OffsetT - surface.vmin;
					if ( u < 0 || v < 0 || u > (surface.size.x - 1) * 16 || v > (surface.size.y - 1) * 16 ) continue;
					int texel = face.LightmapOffset + (int)(u / 16) + (int)(v / 16) * (int)surface.size.x;
					if ( (uint)texel < file.LightmapData.Length ) return (id, texel);
				}
				index = a < 0 ? node.Front : node.Back;
				start = hit;
			}
			return (-1, -1);
		}
	}
}

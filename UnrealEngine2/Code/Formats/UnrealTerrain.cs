using System;
using System.IO;
using static System.Buffers.Binary.BinaryPrimitives;

namespace UnrealEngine2.Formats;

internal sealed partial class UnrealTerrain
{
	public Vector3[] Points { get; }
	public int Width { get; }
	public int Height { get; }
	public Layer[] Layers { get; } = new Layer[32];
	public Color32[] Colors { get; }
	public Decoration[] Decorations { get; } = [];
	internal sealed class Layer
	{
		public int Material, AlphaMap;
		Vector2 x, y, z, origin;
		public Vector2 UV( Vector3 p ) => x * p.x + y * p.y + z * p.z + origin;
		public Vector4 U => new( x.x, y.x, z.x, origin.x );
		public Vector4 V => new( x.y, y.y, z.y, origin.y );

		public Layer( ExportReader reader )
		{
			while ( reader.ReadTag( out var field ) )
			{
				switch ( field.Name )
				{
					case "Texture": Material = reader.ReadIndex(); break;
					case "AlphaMap": AlphaMap = reader.ReadIndex(); break;
					case "TerrainMatrix":
						while ( reader.ReadTag( out var row ) )
						{
							var xy = Vector2.Zero;
							while ( reader.ReadTag( out var cell ) )
							{
								if ( cell.Name == "X" ) xy.x = reader.ReadSingle();
								if ( cell.Name == "Y" ) xy.y = reader.ReadSingle();
								reader.BaseStream.Position = cell.End;
							}
							switch ( row.Name )
							{
								case "XPlane": x = xy; break;
								case "YPlane": y = xy; break;
								case "ZPlane": z = xy; break;
								case "WPlane": origin = xy; break;
							}
						}
						continue;
				}
				reader.BaseStream.Position = field.End;
			}
		}
	}
	internal sealed class Decoration
	{
		public int Mesh, DensityMap, ScaleMap, ColorMap, MaxPerQuad, Seed;
		public bool ShowOnTerrain, ShowOnInvisibleTerrain, AlignToTerrain, RandomYaw, LitDirectional, DisregardTerrainLighting;
		public Vector2 Density, Fade, ScaleX, ScaleY, ScaleZ;

		public Decoration( ExportReader reader )
		{
			while ( reader.ReadTag( out var tag ) )
			{
				switch ( tag.Name )
				{
					case "StaticMesh": Mesh = reader.ReadIndex(); break;
					case "DensityMap": DensityMap = reader.ReadIndex(); break;
					case "ScaleMap": ScaleMap = reader.ReadIndex(); break;
					case "ColorMap": ColorMap = reader.ReadIndex(); break;
					case "MaxPerQuad": MaxPerQuad = reader.ReadInt32(); break;
					case "Seed": Seed = reader.ReadInt32(); break;
					case "ShowOnTerrain": ShowOnTerrain = reader.ReadInt32() != 0; break;
					case "ShowOnInvisibleTerrain": ShowOnInvisibleTerrain = reader.ReadInt32() != 0; break;
					case "LitDirectional": LitDirectional = reader.ReadInt32() != 0; break;
					case "DisregardTerrainLighting": DisregardTerrainLighting = reader.ReadInt32() != 0; break;
					case "AlignToTerrain": AlignToTerrain = reader.ReadInt32() != 0; break;
					case "RandomYaw": RandomYaw = reader.ReadInt32() != 0; break;
					case "DensityMultiplier": Density = reader.ReadRange( tag ); continue;
					case "FadeoutRadius": Fade = reader.ReadRange( tag ); continue;
					case "ScaleMultiplier":
						while ( reader.ReadTag( out var axis ) )
						{
							switch ( axis.Name )
							{
								case "X": ScaleX = reader.ReadRange( axis ); break;
								case "Y": ScaleY = reader.ReadRange( axis ); break;
								case "Z": ScaleZ = reader.ReadRange( axis ); break;
								default: reader.BaseStream.Position = axis.End; break;
							}
						}
						continue;
				}
				reader.BaseStream.Position = tag.End;
			}
		}

	}

	readonly uint[] visible = [], turned = [];
	readonly bool inverted;

	public UnrealTerrain( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		reader.ReadActorHeader( export );
		while ( reader.ReadTag( out var tag ) )
		{
			switch ( tag.Name )
			{
				case "Layers":
					// Nested object indices can grow when a map is resaved. The struct's
					// field terminator gives its serialized end in those packages.
					Layers[tag.ArrayIndex] = new Layer( reader );
					continue;
				case "DecoLayers":
					int count = reader.ReadIndex();
					if ( count < 0 || count > tag.End - stream.Position ) throw new InvalidDataException( "Invalid decoration layer count." );
					Decorations = new Decoration[count];
					for ( int i = 0; i < count; i++ ) Decorations[i] = new Decoration( reader );
					continue;
				case "QuadVisibilityBitmap": visible = reader.ReadPackedArray( 4, ReadUInt32LittleEndian ); break;
				case "EdgeTurnBitmap": turned = reader.ReadPackedArray( 4, ReadUInt32LittleEndian ); break;
				case "Inverted": inverted = tag.BoolValue; break;
			}
			stream.Position = tag.End;
		}
		int sectors = reader.ReadIndex();
		if ( sectors < 0 || sectors > reader.End - stream.Position ) throw new InvalidDataException( "Invalid terrain sector count." );
		if ( Decorations.Length > 0 ) sectorsForDecor = new Sector[sectors];
		for ( int i = 0; i < sectors; i++ )
		{
			int index = reader.ReadIndex();
			if ( sectorsForDecor is null || index <= 0 ) continue;
			long resume = stream.Position;
			using var sector = new ExportReader( stream, package, package.Exports[index - 1] );
			while ( sector.ReadTag( out var field ) ) stream.Position = field.End;
			sector.ReadIndex(); // Owning TerrainInfo.
			sectorsForDecor[i] = new( sector.ReadInt32(), sector.ReadInt32(), sector.ReadInt32(), sector.ReadInt32() );
			stream.Position = resume;
		}
		Points = reader.ReadPackedArray( 12, b => new Vector3( ReadSingleLittleEndian( b ), ReadSingleLittleEndian( b[4..] ), ReadSingleLittleEndian( b[8..] ) ) );
		reader.Skip( 8 ); // Sector grid dimensions.
		reader.SkipArray( 24 ); // Paired triangle normals.
		reader.Skip( 96 ); // Heightmap and world coordinate frames.
		Width = reader.ReadInt32();
		Height = reader.ReadInt32();
		Colors = reader.ReadColors();
		if ( Width < 0 || Height < 0 || (long)Width * Height > Points.Length ) throw new InvalidDataException( "Invalid terrain dimensions." );
		// Resized heightmaps can retain vertices from a previous, larger grid.
		if ( Width * Height < Points.Length ) Points = Points[..(Width * Height)];
		if ( sectorsForDecor is not null )
			foreach ( var sector in sectorsForDecor )
				if ( sector.X < 0 || sector.Y < 0 || sector.Width < 0 || sector.Height < 0 ||
					(long)sector.X + sector.Width >= Width || (long)sector.Y + sector.Height >= Height )
					throw new InvalidDataException( "Invalid terrain decoration sector." );
	}

	public int[] Triangles( out int[] gridIndices )
	{
		int count = 0;
		for ( int y = 0; y < Height - 1; y++ )
			for ( int x = 0; x < Width - 1; x++ )
				if ( Bit( visible, y * Width + x, true ) ) count++;
		var indices = new int[checked(count * 6)];
		// Keep original grid indices for paint UVs and baked colors when hidden quads leave unused vertices.
		bool compact = count > 0 && count < (Width - 1) * (Height - 1);
		var remap = compact ? new int[Points.Length] : null;
		var source = compact ? new int[Math.Min( Points.Length, count * 4 )] : null;
		int at = 0, used = 0;
		for ( int y = 0; y < Height - 1; y++ )
			for ( int x = 0; x < Width - 1; x++ )
			{
				int a = y * Width + x, b = a + 1, c = a + Width, d = c + 1;
				if ( !Bit( visible, a, true ) ) continue;
				bool flip = Bit( turned, a, false );
				if ( compact )
				{
					a = Map( a );
					b = Map( b );
					c = Map( c );
					d = Map( d );
				}
				if ( flip ) { Add( a, c, b ); Add( b, c, d ); }
				else { Add( a, d, b ); Add( a, c, d ); }
			}
		if ( compact && source.Length != used ) Array.Resize( ref source, used );
		gridIndices = source;
		return indices;

		int Map( int grid )
		{
			if ( remap[grid] == 0 )
			{
				source[used] = grid;
				remap[grid] = ++used;
			}
			return remap[grid] - 1;
		}

		void Add( int a, int b, int c )
		{
			indices[at++] = a;
			indices[at++] = inverted ? c : b;
			indices[at++] = inverted ? b : c;
		}
	}

	static bool Bit( uint[] words, int index, bool fallback ) =>
		index / 32 < words.Length ? (words[index / 32] & (1u << (index % 32))) != 0 : fallback;
}

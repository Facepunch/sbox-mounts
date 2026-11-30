namespace CreationEngine.Formats;

/// <summary>
/// A texture on a quadrant of a cell's land.
/// </summary>
/// <param name="Texture">The landscape texture form, or zero for the game's default.</param>
/// <param name="Opacity">How much of it there is at each vertex of the quadrant.</param>
public sealed record LandLayer( uint Texture, float[] Opacity );

/// <summary>
/// The land of an exterior cell. Rows go north and columns go east.
/// </summary>
public sealed class Landscape
{
	/// <summary>Vertices along each side of a cell, and of one of its quadrants.</summary>
	public const int Size = 33, QuadrantSize = 17;

	public const int Quadrants = 4;

	/// <summary>How far apart vertices are, in the game's units.</summary>
	public const float Spacing = CellIndex.Size / (Size - 1);

	const float HeightScale = 8;

	public float[] Heights { get; private set; }

	/// <summary>Null if they have to be worked out from the heights.</summary>
	public Vector3[] Normals { get; private set; }

	/// <summary>Null if it's all white.</summary>
	public Color32[] Colors { get; private set; }

	/// <summary>The textures of each quadrant, from the bottom up: southwest, southeast, northwest, northeast.</summary>
	public IReadOnlyList<LandLayer>[] Layers { get; } = [[], [], [], []];

	/// <summary>Null if a record has no heights.</summary>
	public static Landscape Read( Plugin plugin, PluginEntry record )
	{
		var land = new Landscape();
		var bases = new uint[Quadrants];
		var layers = new List<(int Order, LandLayer Layer)>[Quadrants];
		for ( int i = 0; i < Quadrants; i++ )
			layers[i] = [];

		LandLayer current = null;
		foreach ( var field in plugin.ReadFields( record ) )
		{
			switch ( field.Type )
			{
				case "VHGT":
					land.Heights = ReadHeights( field );
					break;
				case "VNML":
					land.Normals = new Vector3[Size * Size];
					for ( int i = 0; i < land.Normals.Length; i++ )
						land.Normals[i] = new Vector3( (sbyte)field.Byte( i * 3 ), (sbyte)field.Byte( i * 3 + 1 ), (sbyte)field.Byte( i * 3 + 2 ) ).Normal;
					break;
				case "VCLR":
					land.Colors = new Color32[Size * Size];
					for ( int i = 0; i < land.Colors.Length; i++ )
						land.Colors[i] = field.Color( i * 3 );
					break;
				case "BTXT":
					bases[field.Byte( 4 ) & 3] = plugin.FormId( field );
					break;
				case "ATXT":
					current = new LandLayer( plugin.FormId( field ), new float[QuadrantSize * QuadrantSize] );
					layers[field.Byte( 4 ) & 3].Add( (field.UInt16( 6 ), current) );
					break;
				case "VTXT" when current is not null:
					for ( int i = 0; i + 8 <= field.Data.Length; i += 8 )
					{
						if ( field.UInt16( i ) is var vertex && vertex < current.Opacity.Length )
							current.Opacity[vertex] = field.Single( i + 4 );
					}
					break;
			}
		}
		if ( land.Heights is null )
			return null;

		for ( int i = 0; i < Quadrants; i++ )
		{
			var full = new float[QuadrantSize * QuadrantSize];
			Array.Fill( full, 1 );
			land.Layers[i] = [new LandLayer( bases[i], full ), .. layers[i].OrderBy( x => x.Order ).Select( x => x.Layer )];
		}
		return land;
	}

	static float[] ReadHeights( PluginField field )
	{
		var heights = new float[Size * Size];
		float start = field.Single() * HeightScale;
		for ( int row = 0; row < Size; row++ )
		{
			float height = 0;
			for ( int column = 0; column < Size; column++ )
			{
				float step = (sbyte)field.Byte( 4 + row * Size + column ) * HeightScale;
				height = column == 0 ? start += step : height + step;
				heights[row * Size + column] = height;
			}
		}
		return heights;
	}

	/// <summary>The row and column of a quadrant's first vertex.</summary>
	public static (int Row, int Column) QuadrantOrigin( int quadrant ) => ((quadrant >> 1) * (QuadrantSize - 1), (quadrant & 1) * (QuadrantSize - 1));

	/// <summary>How much of each layer is seen at a vertex of a quadrant, which adds up to one.</summary>
	public static void Weigh( IReadOnlyList<LandLayer> layers, int vertex, Span<float> weights )
	{
		// They're made to add up, and the first is whatever is left. A few go past that.
		float sum = 0;
		int count = Math.Min( layers.Count, weights.Length );
		for ( int i = 1; i < count; i++ )
			sum += weights[i] = Math.Max( layers[i].Opacity[vertex], 0 );

		weights[0] = Math.Max( 1 - sum, 0 );
		for ( int i = 1; i < count && sum > 1; i++ )
			weights[i] /= sum;
	}

	/// <summary>The normal of a vertex.</summary>
	public Vector3 NormalAt( int row, int column )
	{
		if ( Normals is not null )
			return Normals[row * Size + column];

		float At( int r, int c ) => Heights[Math.Clamp( r, 0, Size - 1 ) * Size + Math.Clamp( c, 0, Size - 1 )];
		return new Vector3( At( row, column - 1 ) - At( row, column + 1 ), At( row - 1, column ) - At( row + 1, column ), Spacing * 2 ).Normal;
	}

	/// <summary>The height somewhere in the cell, in the game's units from its corner.</summary>
	public float HeightAt( float x, float y )
	{
		x = Math.Clamp( x / Spacing, 0, Size - 1 );
		y = Math.Clamp( y / Spacing, 0, Size - 1 );
		int column = Math.Min( (int)x, Size - 2 ), row = Math.Min( (int)y, Size - 2 );
		(x, y) = (x - column, y - row);

		int corner = row * Size + column;
		float a = Heights[corner], b = Heights[corner + 1], c = Heights[corner + Size], d = Heights[corner + Size + 1];

		// Goes by the same triangles as the mesh.
		if ( IsFlipped( row, column ) )
			return x + y < 1 ? a + (b - a) * x + (c - a) * y : d + (c - d) * (1 - x) + (b - d) * (1 - y);
		return x > y ? a + (b - a) * x + (d - b) * y : a + (d - c) * x + (c - a) * y;
	}

	/// <summary>Squares are split along one diagonal and the other in turn.</summary>
	public static bool IsFlipped( int row, int column ) => ((row + column) & 1) != 0;
}

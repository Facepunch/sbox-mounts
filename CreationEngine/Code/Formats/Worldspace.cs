namespace CreationEngine.Formats;

/// <summary>
/// Where an exterior cell is in its worldspace.
/// </summary>
public readonly record struct CellIndex( int X, int Y )
{
	/// <summary>The length of a cell's sides, in the game's units.</summary>
	public const float Size = 4096;

	/// <summary>The cell that has a position in the game's units.</summary>
	public static CellIndex At( Vector3 position ) => new( (int)MathF.Floor( position.x / Size ), (int)MathF.Floor( position.y / Size ) );

	/// <summary>Its south west corner, in the game's units.</summary>
	public Vector3 Origin => new( X * Size, Y * Size, 0 );

	/// <summary>How many cells away another is, going by the furthest axis.</summary>
	public int DistanceTo( CellIndex other ) => Math.Max( Math.Abs( X - other.X ), Math.Abs( Y - other.Y ) );
}

/// <summary>
/// A worldspace.
/// </summary>
public sealed record Worldspace
{
	/// <summary>What it has from its parent instead of its own.</summary>
	[Flags]
	public enum ParentUse : ushort
	{
		Land = 1 << 0,
		Lod = 1 << 1,
		Water = 1 << 3,
		Climate = 1 << 4,
	}

	[Flags]
	public enum WorldFlags : byte
	{
		NoLandscape = 1 << 4,
	}

	public uint FormId { get; init; }

	/// <summary>The name it's known by in the editor.</summary>
	public string EditorId { get; init; }

	/// <summary>The last plugin to have its record.</summary>
	public Plugin Plugin { get; init; }

	/// <summary>The groups in each plugin that hold its cells.</summary>
	public IReadOnlyList<(Plugin Plugin, PluginEntry Group)> Children { get; init; } = [];

	public uint Parent { get; init; }
	public ParentUse FromParent { get; init; }
	public WorldFlags Flags { get; init; }

	public uint Climate { get; init; }
	public uint Water { get; init; }
	public uint LodWater { get; init; }

	/// <summary>Where the water is in cells that don't say.</summary>
	public float WaterHeight { get; init; } = float.MinValue;

	public static Worldspace Read( Plugin plugin, PluginEntry record )
	{
		var world = new Worldspace { FormId = record.FormId, Plugin = plugin };
		foreach ( var field in plugin.ReadFields( record ) )
		{
			world = field.Type switch
			{
				"EDID" => world with { EditorId = field.String() },
				"WNAM" => world with { Parent = plugin.FormId( field ) },
				"PNAM" => world with { FromParent = (ParentUse)field.UInt16() },
				"CNAM" => world with { Climate = plugin.FormId( field ) },
				"NAM2" => world with { Water = plugin.FormId( field ) },
				"NAM3" => world with { LodWater = plugin.FormId( field ) },
				"DNAM" => world with { WaterHeight = field.Single( 4 ) },
				"DATA" => world with { Flags = (WorldFlags)field.Byte() },
				_ => world
			};
		}
		return world;
	}
}

/// <summary>
/// A cell in a worldspace.
/// </summary>
public sealed class ExteriorCell
{
	/// <summary>Cells without a water height of their own have a value that's out of range.</summary>
	const float MaxWaterHeight = 1e9f;

	const ushort HasWaterFlag = 1 << 1;

	/// <summary>Its form ID.</summary>
	public uint FormId { get; init; }

	public string EditorId { get; private set; }
	public CellIndex? Index { get; private set; }
	public bool HasWater { get; private set; }

	/// <summary>Null if it's the worldspace's.</summary>
	public float? WaterHeight { get; private set; }

	/// <summary>The water form, or zero for the worldspace's.</summary>
	public uint Water { get; private set; }

	/// <summary>A bit for each quadrant whose land isn't there.</summary>
	public int HiddenLand { get; private set; }

	/// <summary>The groups in each plugin that hold what's inside it.</summary>
	public List<(Plugin Plugin, PluginEntry Group)> Children { get; } = [];

	/// <summary>Take what a record has. Later plugins' come last.</summary>
	public void Read( Plugin plugin, PluginEntry record )
	{
		(EditorId, WaterHeight, Water, HiddenLand) = (null, null, 0, 0);
		foreach ( var field in plugin.ReadFields( record ) )
		{
			switch ( field.Type )
			{
				case "EDID":
					EditorId = field.String();
					break;
				case "DATA":
					HasWater = ((field.Data.Length >= 2 ? field.UInt16() : field.Byte()) & HasWaterFlag) != 0;
					break;
				case "XCLC":
					Index = new CellIndex( field.Int32(), field.Int32( 4 ) );
					HiddenLand = field.Data.Length >= 12 ? field.Byte( 8 ) & 15 : 0;
					break;
				case "XCLW":
					float height = field.Single();
					WaterHeight = MathF.Abs( height ) < MaxWaterHeight ? height : null;
					break;
				case "XCWT":
					Water = plugin.FormId( field );
					break;
			}
		}
	}
}

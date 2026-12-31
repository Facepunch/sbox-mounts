namespace FromSoftware;

/// <summary>The game's table of what people can do with objects.</summary>
static class ObjActParam
{
	const int RowSize = 32;

	/// <summary>What people do to open an ordinary door, and a large one. Levers, chests and the like have others.</summary>
	const int OpenDoor = 7110, OpenLargeDoor = 7120;

	/// <summary>The rows that open doors, each with the number of the door's animation.</summary>
	public static Dictionary<int, int> ReadDoors( ArchiveData data )
	{
		var doors = new Dictionary<int, int>();
		foreach ( var (number, place) in Param.Rows( data, "ObjActParam", RowSize ) )
			if ( data.UInt16( place + 14 ) is OpenDoor or OpenLargeDoor ) doors[number] = data.Byte( place + 23 );
		return doors;
	}
}

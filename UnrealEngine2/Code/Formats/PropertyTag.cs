using System;
using System.IO;

namespace UnrealEngine2.Formats;

internal readonly record struct PropertyTag( string Name, int Type, int ArrayIndex, bool BoolValue, long End )
{
	public static bool Read( BinaryReader reader, string[] names, long limit, out PropertyTag tag )
	{
		tag = default;
		int name = reader.ReadIndex();
		if ( (uint)name >= names.Length || reader.BaseStream.Position > limit ) throw new InvalidDataException( "Invalid property name." );
		if ( names[name].Equals( "None", StringComparison.OrdinalIgnoreCase ) ) return false;
		int info = reader.ReadByte(), type = info & 15;
		if ( type == 10 ) reader.ReadIndex(); // Struct type name.
		int size = ((info >> 4) & 7) switch
		{
			0 => 1, 1 => 2, 2 => 4, 3 => 12, 4 => 16, 5 => reader.ReadByte(), 6 => reader.ReadUInt16(), _ => reader.ReadInt32()
		};
		bool flag = (info & 128) != 0;
		int index = 0;
		if ( type != 3 && flag )
		{
			index = reader.ReadByte();
			if ( index >= 192 ) index = ((index & 63) << 24) | (reader.ReadByte() << 16) | (reader.ReadByte() << 8) | reader.ReadByte();
			else if ( index >= 128 ) index = ((index & 127) << 8) | reader.ReadByte();
		}
		long end = reader.BaseStream.Position + (type == 3 ? 0 : size);
		if ( size < 0 || end > limit ) throw new InvalidDataException( "Property exceeds its export." );
		tag = new( names[name], type, index, type == 3 && flag, end );
		return true;
	}
}

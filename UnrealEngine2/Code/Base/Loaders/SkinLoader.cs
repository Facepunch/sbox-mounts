using UnrealEngine2.Formats;

namespace UnrealEngine2.Base;

internal static class SkinLoader
{
	public static string[] Read( ExportReader reader, PropertyTag tag, UnrealPackage package, string owner ) => reader.ReadArray( tag, () =>
	{
		int id = reader.ReadIndex();
		return id == 0 ? null : GameMount.MaterialPath( package.ClassName( id ), package.ObjectPath( id, owner ) ) + ".vmat";
	} );
}

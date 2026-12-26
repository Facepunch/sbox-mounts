using System;

namespace Wolf3D;

/// <summary>One complete retail set. Do not combine files across installations.</summary>
internal sealed record RetailFiles( string Folder, string Maps, string Extension, string Shared )
{
	public string MapHead => $"{Folder}MAPHEAD.{Extension}";
	public string MapData => $"{Folder}{Maps}.{Extension}";
	public string Swap => $"{Folder}VSWAP.{Extension}";
	public string GamePal => $"{Folder}GAMEPAL.PAL";

	public bool Complete( Func<string, bool> exists ) =>
		exists( MapHead ) && exists( MapData ) && exists( Swap ) &&
		exists( $"{Folder}VGAHEAD.{Shared}" ) && exists( $"{Folder}VGADICT.{Shared}" ) &&
		exists( $"{Folder}VGAGRAPH.{Shared}" ) && exists( $"{Folder}AUDIOHED.{Shared}" ) &&
		exists( $"{Folder}AUDIOT.{Shared}" );

	public static RetailFiles For( Edition game ) => game switch
	{
		Edition.Wolf => new( "base/", "GAMEMAPS", "WL6", "WL6" ),
		Edition.Spear => new( "base/", "GAMEMAPS", "SD1", "SOD" ),
		_ => throw new ArgumentOutOfRangeException( nameof( game ) )
	};

	// Only m1 in the bundled release is the original campaign. Standalone .SOD can be a mission pack.
	public static RetailFiles BundledSpear => new( "base/m1/", "GAMEMAPS", "SOD", "SOD" );
}

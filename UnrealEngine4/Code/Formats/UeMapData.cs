using System;

namespace UnrealEngine4.Formats;

public sealed class UeMapInfo
{
	public string PackagePath = string.Empty;
	public string MapName = string.Empty;
	public string Title = string.Empty;
	public string Description = string.Empty;
	public string IconPackage = string.Empty;
	public string BackgroundPackage = string.Empty;
	public string GameBannerPackage = string.Empty;
	public string GameMode = string.Empty;

	public static UeMapInfo? Parse( Ue4Package package )
	{
		var export = package.FindExportByClass( "MapData" );
		if ( export == null && package.Exports.Count > 0 ) export = package.Exports[0];
		if ( export == null ) return null;
		var props = package.GetProperties( export );
		var info = new UeMapInfo
		{
			PackagePath = package.PackagePath,
			MapName = props.Find( "MapName" )?.StringValue ?? string.Empty,
			Title = props.Find( "MapTitle" )?.StringValue ?? string.Empty,
			Description = props.Find( "MapDescription" )?.StringValue ?? string.Empty,
			IconPackage = props.Find( "MapIcon" )?.StringValue ?? string.Empty,
			BackgroundPackage = props.Find( "MapBackground" )?.StringValue ?? string.Empty,
			GameBannerPackage = props.Find( "GameBanner" )?.StringValue ?? string.Empty,
			GameMode = props.Find( "MapGamemode" )?.StringValue ?? string.Empty
		};
		if ( string.IsNullOrEmpty( info.MapName ) )
		{
			var name = info.PackagePath;
			var slash = name.LastIndexOf( '/' );
			name = slash >= 0 ? name[( slash + 1 )..] : name;
			if ( name.EndsWith( "_Info", StringComparison.OrdinalIgnoreCase ) ) name = name[..^5];
			info.MapName = name;
		}
		if ( string.IsNullOrEmpty( info.Title ) ) info.Title = info.MapName;
		return info;
	}
}

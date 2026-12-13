using Doom.Wad;
using System;

namespace Doom;

public sealed partial class GameMount : BaseGameMount
{
	private const long AppId = 2280;
	public override string Ident => "doom";
	public override string Title => "DOOM + DOOM II";
	public override long? SteamAppId => AppId;

	public IReadOnlyDictionary<int, ThingType> ThingTable => ThingTypes.All;
	public IReadOnlyList<TextureAnimation> AnimationTable => TextureAnimations.Vanilla;

	/// <summary>World units per map unit. Thing prefabs are built at this scale, and maps default to it.</summary>
	internal const float WorldUnitsPerMapUnit = 1.5f;
	public float UnitScale => WorldUnitsPerMapUnit;

	internal BaseFileSystem FileSystem { get; private set; }

	private readonly Dictionary<string, WadStack> _stacks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The lookup chain for a mounted WAD (the WAD itself, then its base). Null if it isn't mounted.</summary>
	public WadStack GetWads( string wad ) => _stacks.GetValueOrDefault( wad );

	public string GetSkyTexture( string mapName )
	{
		if ( mapName.Length == 4 && mapName[0] == 'E' && mapName[2] == 'M' && char.IsAsciiDigit( mapName[1] ) )
			return $"SKY{mapName[1]}";

		if ( mapName.StartsWith( "MAP", StringComparison.Ordinal ) && int.TryParse( mapName[3..], out int number ) )
			return number < 12 ? "SKY1" : number < 21 ? "SKY2" : "SKY3";

		return "SKY1";
	}

	protected override void Initialize( InitializeContext context )
	{
		if ( !context.IsAppInstalled( AppId ) )
			return;

		FileSystem = context.GetFileSystem( AppId );
		IsInstalled = FileSystem is not null;
	}

	protected override Task Mount( MountContext context )
	{
		ReleaseWads();
		AmmoPools.Register( context, AmmoPools.Defaults );

		var errors = new List<string>();
		RegisterRereleaseAssets( context, errors );
		// Prefer shipped base-game prefabs in the spawn menu, then register their dependent WADs.
		var stacks = WadLibrary.Open( FileSystem, errors ).OrderBy( x => x.Value.Length )
			.ThenBy( x => x.Value[0].Name.StartsWith( "local/", StringComparison.Ordinal ) )
			.ThenByDescending( x => x.Value[0].Name == "doom2" )
			.ThenByDescending( x => x.Value[0].Maps.Count > 0 );
		foreach ( var (path, layers) in stacks )
		{
			var stack = new WadStack( layers, AnimationTable );
			_stacks.Add( stack.Primary.Name, stack );
			try
			{
				MountWad( context, stack );
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or ArgumentException )
			{
				context.AddError( $"Failed to register {path}: {e.Message}" );
			}
		}

		foreach ( var error in errors ) context.AddError( error );
		IsMounted = _stacks.Count > 0;
		return Task.CompletedTask;
	}

	protected override void Shutdown() => ReleaseWads();

	private void ReleaseWads()
	{
		foreach ( var stack in _stacks.Values )
			stack.Primary.Dispose();
		_stacks.Clear();
		thingPrefabs.Clear();
		menuThings.Clear();
		skyMaterials.Clear();
		recordings.Clear();
		soundtracks.Clear();
	}
}

using System;
using System.IO;
using System.Text.Json;

namespace Source1.Portals;

public interface IBonusMapEvents : ISceneEvent<IBonusMapEvents>
{
	void OnAdvancedMapComplete( BonusMapAccessor map, int completed );
}

/// <summary>Chamber exits unlock challenges or record an Advanced clear for the host.</summary>
[Hide]
public sealed class BonusMapAccessor : Component, IMapInput
{
	[Property] public string FileName { get; set; }
	[Property] public string MapName { get; set; }

	const string SavePath = "sbox-mounts/portal-bonus.json";

	sealed class Progress
	{
		public string File { get; set; }
		public string Map { get; set; }
		public bool Unlocked { get; set; }
		public bool Complete { get; set; }
	}

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser ) => input.ToLowerInvariant() switch
	{
		"unlock" => this.Call( nameof( Unlock ) ),
		"complete" => this.Call( nameof( Complete ) ),
		"save" => this.Call( nameof( Save ) ),
		_ => null
	};

	enum Operation { Load, Unlock, Complete, Save }

	public void Unlock() => UpdateProgress( Operation.Unlock );
	public void Complete() => UpdateProgress( Operation.Complete );
	public void Save() => UpdateProgress( Operation.Save );

	public bool IsUnlocked { get; private set; }
	public bool IsComplete { get; private set; }
	public int AdvancedCompleted { get; private set; }

	protected override void OnStart() => UpdateProgress( Operation.Load );

	void UpdateProgress( Operation operation )
	{
		if ( !Networking.IsHost || string.IsNullOrWhiteSpace( FileName ) || string.IsNullOrWhiteSpace( MapName ) ) return;

		IsUnlocked |= operation == Operation.Unlock;
		IsComplete |= operation == Operation.Complete;
		try
		{
			if ( FileSystem.Data is { } data )
				UpdateDatabase( data, operation == Operation.Load );
		}
		catch ( Exception e ) when ( e is IOException or UnauthorizedAccessException or JsonException )
		{
			Log.Warning( $"Could not update Portal bonus progress: {e.Message}" );
		}

		if ( operation == Operation.Complete )
			Scene.RunEvent<IBonusMapEvents>( x => x.OnAdvancedMapComplete( this, AdvancedCompleted ) );
	}

	void UpdateDatabase( BaseFileSystem data, bool loadOnly )
	{
		// The BSP supplies identifiers only. Never use a map string as a filesystem path.
		List<Progress> entries = data.FileExists( SavePath ) ? data.ReadJson<List<Progress>>( SavePath ) ?? [] : [];
		entries.RemoveAll( x => x?.File is null || x.Map is null );
		var entry = entries.Find( x => x.File == FileName && x.Map == MapName );
		if ( entry is null )
		{
			entry = new Progress { File = FileName, Map = MapName };
			entries.Add( entry );
		}

		IsUnlocked |= entry.Unlocked;
		IsComplete |= entry.Complete;
		entry.Unlocked = IsUnlocked;
		entry.Complete = IsComplete;
		AdvancedCompleted = entries.Count( x => x.Complete && x.File.StartsWith( "scripts/advanced_chambers/", StringComparison.OrdinalIgnoreCase )
			&& x.Map.Contains( "Advanced", StringComparison.OrdinalIgnoreCase ) );

		if ( loadOnly ) return;
		data.CreateDirectory( "sbox-mounts" );
		data.WriteJson( SavePath, entries );
	}
}

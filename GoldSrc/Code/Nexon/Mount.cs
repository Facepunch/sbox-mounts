using System;

namespace GoldSrc.Nexon;

public sealed partial class NexonMount : CounterStrikeMount
{
	internal override string BaseGame => "cstrike";
	internal override bool UseOverviewThumbnails => false;
	public override long AppId => 273110;
	public override string Ident => "csnz";
	public override string Title => "Counter-Strike Nexon";
	public override IReadOnlyList<string> GameDirs => ["cstrike_na_en", "cstrike_na", "fstrike", "estrike", "dstrike", "cstrike", "valve"];

	readonly Dictionary<string, (string Archive, NexonArchive.Entry Entry)> files = new( StringComparer.OrdinalIgnoreCase );

	readonly Dictionary<string, List<string>> resources = new();
	readonly Dictionary<string, Wad> directories = new( StringComparer.OrdinalIgnoreCase );

	internal override bool IsModelCompanion( HashSet<string> models, string path ) => false; // Classified by the archive index.
	internal override IEnumerable<string> EnumerateContent( string dir ) => resources.GetValueOrDefault( dir ) ?? [];
	internal override Wad OpenWad( string path ) => directories.GetValueOrDefault( path );
	internal override Stream OpenContent( string path ) => new MemoryStream( ReadContent( path ), writable: false );

	internal override string WeaponSequence( HalfLife.StudioWeapon weapon, string name ) => (weapon, name) switch
	{
		(CounterStrike.Scout, "shoot") => $"shoot_{Game.Random.Int( 1, 2 )}",
		(CounterStrike.Tmp, "shoot") => $"shoot_{Game.Random.Int( 1, 3 )}",
		_ => name
	};

	internal override string ReadText( string path )
	{
		using var reader = new StreamReader( OpenContent( path ) );
		return reader.ReadToEnd();
	}

	internal override bool HasContent( string path ) => files.ContainsKey( path );

	internal override byte[] ReadContent( string path )
	{
		var (archive, entry) = files[path];
		using var stream = FileSystem.OpenRead( archive );
		return NexonArchive.Read( stream, entry );
	}

	protected override Task Mount( MountContext context )
	{
		byte[] scratch = [];
		foreach ( var dir in GameDirs )
		{
			string archive = $"Data/{dir}.nar";
			if ( !FileSystem.FileExists( archive ) ) continue;
			using var stream = FileSystem.OpenRead( archive );
			var entries = IndexArchive( stream, ref scratch, out var key );
			files.EnsureCapacity( files.Count + entries.Count );
			var paths = resources[dir] = new( entries.Count );
			foreach ( var (entry, kind, wad) in entries )
			{
				if ( !files.TryAdd( entry.Path, (archive, entry) ) || kind == Kind.Dependency ) continue;
				paths.Add( entry.Path );
				if ( wad is not null ) directories.Add( entry.Path, wad );
			}
			if ( labelIndex is null && files.ContainsKey( $"{dir}/{Labels}" ) ) labelIndex = key;
		}

		try
		{
			return files.Count == 0 ? Task.CompletedTask : base.Mount( context );
		}
		finally
		{
			resources.Clear();
			directories.Clear();
		}
	}

	protected override void Shutdown()
	{
		Actors.Clear();
		studioTextures.Clear();
		labelIndex = null;
		files.Clear();
		resources.Clear();
		directories.Clear();
		lock ( wadCache )
		{
			wadCache.Clear();
			wadBytes = 0;
		}
		base.Shutdown();
	}
}

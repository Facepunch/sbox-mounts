using System;

namespace GoldSrc.Nexon;

public sealed partial class NexonMount : GameMount
{
	internal override GoldSrcSurfaceProfile SurfaceProfile => GoldSrcSurfaceProfile.CounterStrike;
	public override long AppId => 273110;
	public override string Ident => "csnz";
	public override string Title => "Counter-Strike Nexon";
	public override IReadOnlyList<string> GameDirs => ["cstrike_na_en", "cstrike_na", "fstrike", "estrike", "dstrike", "cstrike", "valve"];

	readonly Dictionary<string, (string Archive, NexonArchive.Entry Entry)> files = new( StringComparer.OrdinalIgnoreCase );

	internal override string ReadText( string path )
	{
		using var reader = new StreamReader( new MemoryStream( ReadContent( path ) ) );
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
		files.Clear();
		foreach ( var dir in GameDirs )
		{
			string archive = $"Data/{dir}.nar";
			if ( !FileSystem.FileExists( archive ) ) continue;
			using var stream = FileSystem.OpenRead( archive );
			foreach ( var entry in NexonArchive.ReadDirectory( stream ) )
			{
				if ( !files.TryAdd( entry.Path, (archive, entry) ) ) continue;
				if ( entry.Path.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) )
					context.Add( ResourceType.Sound, entry.Path, new WavSoundLoader( entry.Path ) );
			}
		}

		MountSurfaces( context );
		MountActors( context );
		IsMounted = files.Count > 0;
		return Task.CompletedTask;
	}

	protected override void Shutdown()
	{
		Actors.Clear();
		files.Clear();
		base.Shutdown();
	}
}

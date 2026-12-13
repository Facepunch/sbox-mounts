using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	private void MountParticles( MountContext context, FileIndex files, SourceIndexCache cache )
	{
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		const string manifest = "particles/particles_manifest.txt";
		IEnumerable<string> declared = [];
		if ( files.Files.TryGetValue( manifest, out var source ) )
		{
			try
			{
				// '!' requests precaching. The rest is the PCF's content path.
				declared = ScriptManifest.Read( source.ReadText(), manifest, "particles_manifest", "file" )
					.Select( path => path.TrimStart( '!' ) ).ToArray();
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{manifest}: {e.Message}" );
			}
		}

		// Loose or map-specific systems remain available, but duplicate definitions in
		// unlisted fallback PCFs must not displace the game's selected effect.
		var paths = files.Files.Keys.Where( path => path.EndsWith( ".pcf", StringComparison.OrdinalIgnoreCase ) )
			.Order( StringComparer.OrdinalIgnoreCase );
		foreach ( var path in declared.Concat( paths ).Distinct( StringComparer.OrdinalIgnoreCase ) )
		{
			if ( !files.Files.TryGetValue( path, out var sourceFile ) ) continue;
			try
			{
				var systems = IndexParticles( cache, path, sourceFile );
				var file = new Lazy<PcfFile>( () => PcfFile.Read( GetFileBytes( path ) ) );
				foreach ( var name in systems )
				{
					if ( !names.Add( name ) ) continue;
					context.Add( ResourceType.PrefabFile, $"particles/{Uri.EscapeDataString( name.ToLowerInvariant() )}.prefab",
						new SourceParticlePrefabLoader( path, file, name ) );
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{path}: particles were not imported: {e.Message}" );
			}
		}
	}

	private string[] IndexParticles( SourceIndexCache cache, string path, SourceFile source )
	{
		// Archive directories already describe the uncompressed payload, including VPK preload data.
		if ( source.Package?.GetChecksum( source.Filename ) is { Crc: not 0 } entry )
			return cache.GetOrAdd( $"pcf:{entry.Crc:x8}:{entry.Length}:{path}", () => PcfFile.ReadSystemNames( GetFileBytes( path ) ) );

		var data = GetFileBytes( path );
		return cache.GetOrAdd( $"pcf:{SourceIndexCache.Hash( data )}", () => PcfFile.ReadSystemNames( data ) );
	}
}

using System;

namespace Source1;

public abstract partial class SourceGameMount
{
	private void MountParticles( MountContext context, FileIndex files )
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
			if ( !files.Files.TryGetValue( path, out var fileSource ) ) continue;
			try
			{
				using var input = fileSource.Open();
				using var data = new MemoryStream();
				input.CopyTo( data );
				var file = PcfFile.Read( data.ToArray() );
				foreach ( var system in file.Systems )
				{
					if ( !names.Add( system.Name ) ) continue;
					context.Add( ResourceType.PrefabFile, $"particles/{Uri.EscapeDataString( system.Name.ToLowerInvariant() )}.prefab",
						new SourceParticlePrefabLoader( path, system ) );
				}
			}
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
			{
				Log.Trace( $"{path}: particles were not imported: {e.Message}" );
			}
		}
	}
}

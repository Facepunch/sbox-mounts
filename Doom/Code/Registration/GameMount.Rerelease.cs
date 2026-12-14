using System;
using System.IO.Compression;

namespace Doom;

partial class GameMount
{
	private const string ArchivePath = "rerelease/Common.kpf";
	private const string FinaleEntry = "localization/loc_english.txt";
	private Lazy<Dictionary<string, string>> finaleTexts;
	internal string FinaleText( string key ) => key is null ? null : finaleTexts?.Value.GetValueOrDefault( key );

	internal string CrosshairPath { get; private set; }

	private void RegisterRereleaseAssets( MountContext context, List<string> errors )
	{
		finaleTexts = null;
		CrosshairPath = null;
		if ( !FileSystem.FileExists( ArchivePath ) ) return;
		try
		{
			using var stream = FileSystem.OpenRead( ArchivePath );
			using var archive = new ZipArchive( stream, ZipArchiveMode.Read );
			if ( archive.GetEntry( "reticle/cross_sm.png" ) is { } crosshair )
			{
				var loader = new ReticleTexture( crosshair.FullName ) { Flags = ResourceFlags.DeveloperOnly };
				context.Add( ResourceType.Texture, "hud/cross_sm", loader );
				CrosshairPath = loader.Path;
			}
			if ( archive.GetEntry( FinaleEntry ) is not null ) finaleTexts = new( ReadFinaleTexts );
		}
		catch ( Exception ex ) when ( ex is IOException or InvalidDataException )
		{
			errors.Add( $"{ArchivePath}: {ex.Message}" );
		}
	}

	private Dictionary<string, string> ReadFinaleTexts()
	{
		var texts = new Dictionary<string, string>();
		try
		{
			using var stream = FileSystem.OpenRead( ArchivePath );
			using var archive = new ZipArchive( stream, ZipArchiveMode.Read );
			if ( archive.GetEntry( FinaleEntry ) is not { } entry ) return texts;
			using var reader = new StreamReader( entry.Open() );
			while ( reader.ReadLine() is { } line )
			{
				int equals = line.IndexOf( '=' );
				if ( equals < 0 ) continue;
				var key = line.AsSpan( 0, equals ).Trim();
				if ( key.Length != 6 || !key.EndsWith( "TEXT" ) ) continue;
				var value = line.AsSpan( equals + 1 ).Trim();
				if ( value is ['"', .., '"'] ) texts[key.ToString()] = value[1..^1].ToString().Replace( "\\n", "\n" ).Replace( "\\\"", "\"" );
			}
		}
		catch ( Exception ex ) when ( ex is IOException or InvalidDataException )
		{
			Log.Warning( $"{ArchivePath}/{FinaleEntry}: {ex.Message}" );
		}
		return texts;
	}

	private sealed class ReticleTexture( string entryName ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			using var stream = Host.FileSystem.OpenRead( ArchivePath );
			using var archive = new ZipArchive( stream, ZipArchiveMode.Read );
			if ( archive.GetEntry( entryName ) is not { } entry ) return null;
			using var image = entry.Open();
			var png = new byte[checked((int)entry.Length)];
			image.ReadExactly( png );
			using var bitmap = Bitmap.CreateFromBytes( png );
			return bitmap is null ? null : Texture.Create( bitmap.Width, bitmap.Height, ImageFormat.RGBA8888 )
				.WithName( Path ).WithData( bitmap.GetPixels32() ).Finish();
		}
	}
}

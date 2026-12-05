namespace IdTech3.jedi;

public abstract partial class JediMount
{
	private readonly Dictionary<string, SoundFile> weaponLoops = new( StringComparer.OrdinalIgnoreCase );

	internal SoundFile LoadWeaponSample( string name, bool loop )
	{
		lock ( gate )
		{
			name = Normalize( name );
			if ( name == null || fileSystem == null )
				return null;
			var stem = System.IO.Path.ChangeExtension( name, null );
			var path = new[] { stem + ".wav", stem + ".mp3" }.FirstOrDefault( p => fileSystem.Exists( p ) );
			if ( path == null )
				return null;
			if ( !loop )
				return SoundFile.Load( $"mount://{Ident}/{path}.vsnd" );
			if ( weaponLoops.TryGetValue( path, out var cached ) )
				return cached;
			var bytes = ReadFile( path );
			var options = new SoundFile.LoadOptions { Loop = true };
			string key = "jediacademy/loop/" + path + ".vsnd";
			return weaponLoops[path] = path.EndsWith( ".mp3" ) ? SoundFile.FromMp3( key, JediAudio.Mp3Payload( bytes ), options ) : SoundFile.FromWav( key, bytes, options );
		}
	}
}

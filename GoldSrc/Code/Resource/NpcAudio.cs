using System;

namespace GoldSrc;

[Library]
internal sealed partial class NpcAudio
{
	internal static NpcAudio Empty { get; } = new();

	readonly string _mountIdent;
	readonly Dictionary<string, string> _files = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, List<string>> _variants = new( StringComparer.OrdinalIgnoreCase );

	private NpcAudio() { }

	internal NpcAudio( GameMount mount )
	{
		_mountIdent = mount.Ident;
		var sounds = mount.GetAll( ResourceType.Sound ).OfType<WavSoundLoader>().ToArray();
		foreach ( var dir in mount.GameDirs )
		{
			var prefix = $"{dir}/sound/";
			foreach ( var sound in sounds )
			{
				if ( !sound.RelativePath.StartsWith( prefix, StringComparison.OrdinalIgnoreCase ) )
					continue;

				var file = sound.RelativePath[prefix.Length..^".vsnd".Length];
				if ( !_files.TryAdd( file, sound.Path ) )
					continue;

				var stem = file.AsSpan( 0, file.Length - ".wav".Length );
				while ( !stem.IsEmpty && char.IsAsciiDigit( stem[^1] ) )
					stem = stem[..^1];
				var key = stem.ToString();
				if ( !_variants.TryGetValue( key, out var variants ) )
					_variants.Add( key, variants = [] );
				variants.Add( sound.Path );
			}
		}
		if ( mount.FindFile( "sound/sentences.txt" ) is { } sentences )
			IndexSpeechGroups( mount.ReadText( sentences ) );
	}

	internal string Find( string sample )
	{
		if ( string.IsNullOrWhiteSpace( sample ) )
			return null;
		if ( sample.EndsWith( ".wav", StringComparison.OrdinalIgnoreCase ) )
			return _files.GetValueOrDefault( sample.TrimStart( '*' ).Replace( '\\', '/' ) );
		if ( !_variants.TryGetValue( sample, out var sounds ) )
			return null;
		return sounds[Game.Random.Int( 0, sounds.Count - 1 )];
	}

	internal bool Emit( string sample, Vector3 position, float volume = 1, float pitch = 1, Maps.MapNpc speaker = null, float attenuation = GoldSrcSoundEvents.Normal )
	{
		if ( sample?.StartsWith( '!' ) == true )
		{
			var name = sample[1..];
			return EmitSentence( _sentences.ContainsKey( name ) ? sample : name, position, volume, pitch, speaker, attenuation );
		}
		var path = Find( sample );
		if ( path is null )
			return false;
		Broadcast( path, position, volume, pitch, speaker, attenuation );
		return true;
	}

	internal void Emit( string sample, PlayerController player )
	{
		if ( player.IsValid() && Find( sample ) is { } path ) PlayOnPlayer( path, player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayOnPlayer( string path, PlayerController player )
	{
		if ( !player.IsValid() ) return;
		var handle = Play( path, player.WorldPosition );
		GoldSrcSoundEvents.Follow( handle, player.GameObject );
		if ( !player.IsProxy ) GoldSrcSoundEvents.SetListenerLocal( handle );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Broadcast( string path, Vector3 position, float volume, float pitch, Maps.MapNpc speaker, float attenuation )
	{
		if ( speaker.IsValid() ) speaker.BeginVoice();
		var handle = Play( path, position, volume, pitch, attenuation );
		if ( speaker.IsValid() ) speaker.TrackVoice( handle );
	}

	internal static SoundHandle Play( string path, Vector3 position, float volume = 1, float pitch = 1, float attenuation = GoldSrcSoundEvents.Normal ) =>
		Application.IsDedicatedServer || path is null ? null : GoldSrcSoundEvents.Play( SoundFile.Load( path ), position, volume, pitch, attenuation );
}

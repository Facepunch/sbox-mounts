using System;
using System.IO;

namespace Descent;

public partial class GameMount
{
	internal HmiSong ReadMusic( int track )
	{
		var path = _fileSystem.FindFile( "", "hmimdrv.386", true ).FirstOrDefault();
		if ( path is null ) throw new InvalidDataException( "HMIMDRV.386 is missing" );
		using var file = _fileSystem.OpenRead( path );
		file.Position = 92;
		var driver = new byte[0x31ac];
		file.ReadExactly( driver );
		using var archive = OpenHog();
		return new HmiSong( _hog, archive, driver, track );
	}
}

// Local scene audio. A map selects the song, each listener owns one live chip and stream.
public sealed class DescentMusic : Component
{
	HmiSong _song;
	SoundStream _stream;
	SoundHandle _handle;
	short[] _block;
	GameMount _mount;
	int _generation;
	bool _repeat, _ending;

	internal void PlayLevel( int level )
	{
		if ( level == 0 ) throw new ArgumentOutOfRangeException( nameof( level ) );
		Play( 5 + (level < 0 ? -(level % 22) : (level - 1) % 22), true );
	}

	internal void Play( int track, bool repeat )
	{
		Stop();
		if ( Application.IsHeadless || GameMount.Current is not { } mount ) return;
		try
		{
			_song = mount.ReadMusic( track );
			_mount = mount;
			_generation = mount.AudioGeneration;
			_repeat = repeat;
			_ending = false;
			_block = new short[1024];
			_stream = new SoundStream( HmiSong.Rate, 1 );
			Pump();
			_handle = _stream.Play();
			if ( _handle.IsValid() ) _handle.ListenLocal = true;
		}
		catch ( Exception e ) when ( MusicDataError( e ) ) { Failed( e ); }
	}

	// Music is optional. The FM interpreter can reject a driver both
	// during startup and when a later event first exercises a routine.
	static bool MusicDataError( Exception e ) => e is IOException or InvalidDataException
		or ArgumentException or IndexOutOfRangeException;

	void Failed( Exception e )
	{
		Stop();
		Log.Warning( $"Descent music stopped. {e.Message}" );
	}

	void Pump()
	{
		while ( !_ending && _stream.QueuedSampleCount < HmiSong.Rate / 10 && _stream.MaxWriteSampleCount >= _block.Length )
		{
			int count = _song.Fill( _block, _repeat );
			if ( count > 0 ) _stream.WriteData( _block.AsSpan( 0, count ) );
			_ending = count < _block.Length;
		}
	}

	protected override void OnUpdate()
	{
		if ( _stream is null ) return;
		if ( GameMount.Current != _mount || _generation != _mount.AudioGeneration ||
			!_handle.IsValid() || (_ending && _stream.QueuedSampleCount == 0) ) Stop();
		else
		{
			try { Pump(); }
			catch ( Exception e ) when ( MusicDataError( e ) ) { Failed( e ); }
		}
	}

	protected override void OnDisabled() => Stop();
	internal void Stop()
	{
		if ( _handle.IsValid() ) _handle.Stop( 0 );
		_stream?.Dispose();
		_stream = null;
		_handle = null;
		_song = null;
		_block = null;
		_mount = null;
	}
}

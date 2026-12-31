namespace Descent;

public partial class GameMount
{
	internal int AudioGeneration { get; private set; }
	short[] _bossLoop;
	internal short[] BossLoop()
	{
		if ( _bossLoop is not null ) return _bossLoop;
		int index = Pig.SoundIndex( 183 );
		if ( (uint)index >= Pig.Sounds.Count ) return null;
		var bytes = Pig.ReadSound( Pig.Sounds[index] );
		_bossLoop = new short[bytes.Length];
		for ( int i = 0; i < bytes.Length; i++ ) _bossLoop[i] = (short)((bytes[i] - 128) * 256);
		return _bossLoop;
	}
}

public sealed partial class DescentRobot
{
	// The Lua boss01_loop.wav is the entire PIG sample with loop metadata.
	// A teleport restarts it. A late joiner also needs to know the loop is active.
	[Sync] private int AmbientRevision { get; set; }
	int _playingRevision, _audioGeneration, _cursor;
	SoundStream _ambient;
	SoundHandle _voice;

	void StopAmbient()
	{
		if ( _voice.IsValid() ) _voice.Stop( 0 );
		_ambient?.Dispose();
		_voice = null;
		_ambient = null;
		_cursor = _playingRevision = 0;
	}

	void UpdateAmbient()
	{
		if ( Application.IsHeadless ) return;
		if ( AmbientRevision == 0 || GameMount.Current is not { } mount )
		{
			if ( _ambient is not null ) StopAmbient();
			return;
		}
		if ( _playingRevision != AmbientRevision || _audioGeneration != mount.AudioGeneration ) StopAmbient();
		if ( mount.BossLoop() is not { Length: > 0 } sample ) return;
		_ambient ??= new SoundStream( 11025, 1 );
		_audioGeneration = mount.AudioGeneration;
		_playingRevision = AmbientRevision;
		while ( _ambient.QueuedSampleCount < 2205 && _ambient.MaxWriteSampleCount > 0 )
		{
			int size = System.Math.Min( _ambient.MaxWriteSampleCount, sample.Length - _cursor );
			_ambient.WriteData( System.MemoryExtensions.AsSpan( sample, _cursor, size ) );
			_cursor = (_cursor + size) % sample.Length;
		}
		_voice ??= _ambient.Play();
		if ( _voice.IsValid() ) _voice.Position = WorldPosition;
	}
}

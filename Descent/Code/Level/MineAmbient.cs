using System;
using Point = Descent.RetailMine.Point;

namespace Descent;

internal sealed partial class RetailMine
{
	internal Point Center( int segment, int side = -1 )
	{
		Point sum = default;
		int count = side < 0 ? 8 : 4;
		for ( int i = 0; i < count; i++ )
			sum += Points.Span[side < 0 ? Segments.Span[segment].Vertices.Span[i] : Corner( segment, side, i )];
		return sum.Scale( 65536 / count );
	}

	// GAMESEG.C find_connected_distance. Adjacent cells use direct distance even
	// with a wall. Longer routes go through intermediate segment centers only.
	internal int SoundDistance( Point from, int start, Point to, int target, Func<int, int, bool> renderPast )
		=> (to - from).QuickLength() >= 320 * 65536 ? -1 : ConnectedDistance( from, start, to, target, 16, renderPast );

	internal int ConnectedDistance( Point from, int start, Point to, int target, int limit, Func<int, int, bool> pass )
	{
		if ( start == target ) return (to - from).QuickLength();
		for ( int i = 0; i < 6; i++ ) if ( GetSide( start, i ).Child == target ) return (to - from).QuickLength();
		Span<int> parent = stackalloc int[Segments.Length];
		Span<int> queue = stackalloc int[Segments.Length];
		Span<byte> depth = stackalloc byte[Segments.Length];
		parent.Fill( -1 );
		parent[start] = start;
		queue[0] = start;
		depth[start] = 0;
		int tail = 1;
		for ( int head = 0; head < tail; head++ )
		{
			int s = queue[head];
			if ( s == target )
			{
				int length = 0;
				for ( int p = parent[s]; p != start; p = parent[p] )
				{
					var center = Center( p );
					length += (to - center).QuickLength();
					to = center;
				}
				return length + (to - from).QuickLength();
			}
			for ( int i = 0; i < 6; i++ )
			{
				int child = GetSide( s, i ).Child;
				if ( child < 0 || parent[child] >= 0 || !pass( s, i ) ) continue;
				if ( depth[s] + 1 == limit ) return -1;
				depth[child] = (byte)(depth[s] + 1);
				queue[tail++] = child;
				parent[child] = s;
			}
		}
		return -1;
	}
}

public partial class GameMount
{
	// Only one sample is referenced by the 36 retail eclip sound sources.
	byte[] _fan;
	internal byte[] FanSample() => _fan ??= Pig.ReadSound( Pig.Sounds[Pig.SoundIndex( 121 )] );
}

public sealed partial class DescentLevel
{
	sealed class Fan( int segment, Point position )
	{
		internal readonly int Segment = segment;
		internal readonly Point Position = position;
		internal int Cursor, Left, Right;
	}
	List<Fan> _fans;
	Func<int, int, bool> _renderPast;
	int _listener = -1;
	SoundStream _fanStream;
	SoundHandle _fanVoice;
	short[] _stereo;

	internal static SoundHandle LocalSample( int sound, float volume, Vector3? source = null )
	{
		var mount = GameMount.Current;
		if ( Application.IsHeadless || mount?.Pig == null ) return null;
		int index = mount.Pig.SoundIndex( sound );
		if ( (uint)index >= mount.Pig.Sounds.Count || SoundFile.Load( mount.SoundPaths[index] ) is not { } sample ) return null;
		var voice = Sound.PlayFile( sample );
		if ( !voice.IsValid() ) return null;
		if ( source is { } position ) voice.Position = position;
		else voice.ListenLocal = true;
		voice.Volume = volume;
		return voice;
	}

	void BuildFans()
	{
		if ( Application.IsHeadless ) return;
		for ( int s = 0; s < Mine.Segments.Length; s++ )
			for ( int i = 0; i < 6; i++ )
			{
				if ( _pig.OverlaySound( Mine.GetSide( s, i ).Overlay ) != 121 ) continue;
				(_fans ??= []).Add( new Fan( s, Mine.Center( s, i ) ) );
			}
		if ( _fans != null ) _renderPast = RenderPast;
	}

	bool RenderPast( int segment, int side )
	{
		int wall = Mine.GetSide( segment, side ).Wall;
		if ( wall < 0 ) return true;
		if ( Mine.Walls.Span[wall].Type == 3 && (Walls.States[wall].Flags & 32) == 0 )
			return TransparentWall( segment, side, 0, default );
		return CanFly( segment, side ) || TransparentWall( segment, side, 0, default );
	}

	// GAMESEQ.C set_sound_sources and DIGI.C digi_get_sound_loc.
	// Maximum distance 256 * 5/4, half volume at the emitter.
	bool PositionFans( Point listener, Vector3 right )
	{
		_listener = Mine.FindSegment( listener, _listener );
		bool audible = false;
		foreach ( var fan in _fans )
		{
			int distance = _listener < 0 ? -1 : Mine.SoundDistance( listener, _listener, fan.Position, fan.Segment, _renderPast );
			int volume = distance < 0 ? 0 : Math.Max( 0, 32768 - distance / 320 );
			if ( volume == 0 )
			{
				fan.Left = fan.Right = fan.Cursor = 0;
				continue;
			}
			audible = true;
			float pan = Math.Clamp( (fan.Position - listener).QuickUnit().Direction.Dot( right ), -1f, 1f );
			fan.Left = (int)(volume * (1 - Math.Max( 0, pan )));
			fan.Right = (int)(volume * (1 + Math.Min( 0, pan )));
		}
		return audible;
	}

	void MixFans( byte[] pcm, Span<short> stereo )
	{
		for ( int i = 0; i < stereo.Length; i += 2 )
		{
			int left = 0, right = 0;
			foreach ( var fan in _fans )
			{
				if ( (fan.Left | fan.Right) == 0 ) continue;
				int v = pcm[fan.Cursor++] - 128;
				if ( fan.Cursor == pcm.Length ) fan.Cursor = 0;
				left += v * fan.Left;
				right += v * fan.Right;
			}
			stereo[i] = (short)Math.Clamp( left >> 8, -32768, 32767 );
			stereo[i + 1] = (short)Math.Clamp( right >> 8, -32768, 32767 );
		}
	}

	void UpdateFans()
	{
		if ( _fans == null ) return;
		var camera = Scene.Camera;
		if ( !camera.IsValid() || !PositionFans( LocalPoint( camera.WorldPosition ), WorldRotation.Inverse * camera.WorldRotation.Right ) )
		{
			StopFans();
			return;
		}
		var pcm = GameMount.Current.FanSample();
		_fanStream ??= new SoundStream( 11025, 2 );
		_stereo ??= new short[512];
		for ( int block = 0; block < 5 && _fanStream.QueuedSampleCount < 4096 && _fanStream.MaxWriteSampleCount >= _stereo.Length; block++ )
		{
			MixFans( pcm, _stereo );
			_fanStream.WriteData( _stereo );
		}
		if ( _fanVoice.IsValid() ) return;
		_fanVoice = _fanStream.Play();
		if ( _fanVoice.IsValid() ) _fanVoice.ListenLocal = true;
	}

	void StopFans()
	{
		if ( _fanVoice.IsValid() ) _fanVoice.Stop( 0 );
		_fanStream?.Dispose();
		_fanStream = null;
		_fanVoice = null;
	}
}

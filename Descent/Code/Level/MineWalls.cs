using System;

namespace Descent;

internal sealed partial class PigFile
{
	int EffectsOffset => _clips + MaxVClips * VClipSize + 4;
	int WallOffset( int clip ) => EffectsOffset + MaxEffects * EClipSize + 4 + clip * WClipSize;
	internal int MapBitmap( int texture ) => U16( 8 + texture * 2 ) - 1;
	internal int EffectCount => I32( EffectsOffset - 4 );
	internal (int Texture, int Count, int Interval, int Flags, int Initial) Effect( int i )
	{
		int p = EffectsOffset + i * EClipSize;
		return ((short)U16( p + 90 ), I32( p + 4 ), I32( p + 8 ), I32( p + 94 ), I32( p + 86 ));
	}
	internal int EffectBitmap( int i, int frame ) => U16( EffectsOffset + i * EClipSize + 18 + frame * 2 ) - 1;
	internal int CriticalEffect( int i ) => I32( EffectsOffset + i * EClipSize + 98 );
	// BM.C object metadata follows the cockpit and alternate audio tables.
	int ObjectTable => ObjBitmapOffset + 4 * MaxObjBitmaps + 132 + 4 + 2 * 4 + 2 * MaxSounds;
	// BM.C stores two fixed arrays of four 16.16 vectors after First_multi_bitmap_num.
	int ReactorTable => ObjectTable + 4 + 6 * 100 + 4;
	internal int ReactorGunCount => I32( ReactorTable );
	internal RetailMine.Point ReactorGun( int gun, bool direction )
	{
		int offset = ReactorTable + 4 + 12 * (gun + (direction ? 4 : 0));
		return new( I32( offset ), I32( offset + 4 ), I32( offset + 8 ) );
	}
	internal int ExitModel( bool destroyed ) => I32( ReactorTable + 4 + 24 * 4 + (destroyed ? 4 : 0) );
	internal int ReactorModel()
	{
		// BM.C, after ObjBitmaps, ObjBitmapPtrs, player_ship, cockpits and both sound tables.
		int p = ObjectTable;
		for ( int i = 0; i < I32( p ); i++ )
			if ( _file[p + 4 + i] == 4 ) return _file[p + 104 + i];
		throw new InvalidDataException( "Missing OL_CONTROL_CENTER" );
	}
	internal int DeadModel( int model ) => I32( ObjBitmapOffset - 4 * MaxPolygonModels + model * 4 );
	internal (int Duration, int Count, int Open, int Close, int Flags) WallAnimation( int clip )
	{
		int p = WallOffset( clip );
		return (I32( p ), U16( p + 4 ), (short)U16( p + 46 ), (short)U16( p + 48 ), U16( p + 50 ));
	}
	internal int WallTexture( int clip, int frame ) => U16( WallOffset( clip ) + 6 + 2 * frame );
}

// WALL.C. Only this instance mutates the wall flags, active door list and animation clocks.
internal sealed class MineWalls
{
	readonly RetailMine _mine;
	readonly PigFile _pig;
	internal struct State { internal int Health, Frame, Flags, Phase; }
	internal readonly State[] States;
	readonly int[] _opposite;
	readonly List<(int Front, int Time)> _active = [];
	internal Action<int, int> Sound;
	internal Action<int, int> Fireball { get; set; }
	readonly List<(int Index, int Time)> _exploding = [];
	internal Func<int, bool> Occupied;

	internal MineWalls( RetailMine mine, PigFile pig )
	{
		_mine = mine;
		_pig = pig;
		States = new State[mine.Walls.Length];
		_opposite = new int[States.Length];
		for ( int i = 0; i < States.Length; i++ )
		{
			var w = mine.Walls.Span[i];
			States[i] = new() { Health = w.Health, Flags = w.Flags, Phase = w.State, Frame = -1 };
			int side = mine.ConnectedSide( w.Segment, w.Side );
			_opposite[i] = side < 0 ? -1 : mine.GetSide( mine.GetSide( w.Segment, w.Side ).Child, side ).Wall;
		}
	}

	internal bool CanFly( int segment, int side )
	{
		var s = _mine.GetSide( segment, side );
		if ( s.Child < 0 ) return false;
		if ( s.Wall < 0 ) return true;
		int flags = States[s.Wall].Flags;
		return _mine.Walls.Span[s.Wall].Type switch
		{
			3 or 4 => true,
			1 => (flags & 1) != 0,
			_ => (flags & 2) != 0
		};
	}

	internal bool Hit( int index, int keys, bool player, int damage, bool multiplayerBoss = false )
	{
		var w = _mine.Walls.Span[index];
		if ( w.Type == 1 )
		{
			if ( (States[index].Flags & 1) != 0 ) return false;
			int count = _pig.WallAnimation( w.Clip ).Count;
			int health = States[index].Health -= damage;
			States[_opposite[index]].Health -= damage;
			if ( health < 6553600 / count ) Blast( index );
			else for ( int i = 0; i < count; i++ )
				if ( health < 6553600 * (count - i) / count ) SetFrame( index, i );
			return true;
		}
		if ( !player || w.Type != 2 || (w.Keys is 2 or 4 or 8 && (keys & w.Keys) == 0) ) return false;
		if ( (States[index].Flags & 8) != 0 && !(multiplayerBoss && w.Segment == 595 && w.Side == 5) ) return false;
		Open( index );
		return true;
	}

	void Blast( int i )
	{
		if ( (States[i].Flags & 1) != 0 ) return;
		States[i].Flags |= 1;
		States[_opposite[i]].Flags |= 1;
		var clip = _pig.WallAnimation( _mine.Walls.Span[i].Clip );
		if ( (clip.Flags & 1) == 0 ) SetFrame( i, clip.Count - 1 );
		else if ( _exploding.Count < 10 )
		{
			_exploding.Add( (i, 0) );
			Sound?.Invoke( i, 31 );
		}
	}

	internal void Toggle( int i )
	{
		if ( i < 0 ) return;
		var w = _mine.Walls.Span[i];
		if ( w.Type == 1 ) Blast( i );
		if ( w.Type == 2 && States[i].Phase == 0 ) Open( i );
	}

	void SetFrame( int i, int frame ) => States[i].Frame = States[_opposite[i]].Frame = frame;
	void Phase( int i, int phase ) => States[i].Phase = States[_opposite[i]].Phase = phase;
	void Open( int i )
	{
		if ( States[i].Phase is 1 or 2 ) return;
		var w = _mine.Walls.Span[i];
		var clip = _pig.WallAnimation( w.Clip );
		int time = 0;
		if ( States[i].Phase == 3 )
		{
			for ( int j = 0; j < _active.Count; j++ )
			{
				var door = _active[j];
				int linked = _mine.Walls.Span[door.Front].Linked;
				if ( i != door.Front && i != _opposite[door.Front] && i != linked && (linked < 0 || i != _opposite[linked]) ) continue;
				time = Math.Max( 0, clip.Duration - door.Time );
				_active.RemoveAt( j );
				break;
			}
		}
		Phase( i, 1 );
		if ( w.Linked >= 0 ) Phase( w.Linked, 1 );
		_active.Add( (i, time) );
		if ( clip.Open >= 0 ) Sound?.Invoke( i, clip.Open );
	}

	internal void Tick( int delta )
	{
		// FIREBALL.C do_exploding_wall_frame. Passage opens before the final texture.
		for ( int j = _exploding.Count - 1; j >= 0; j-- )
		{
			var (index, old) = _exploding[j];
			int time = Math.Min( old + delta, 65536 );
			if ( time > 49152 ) SetFrame( index, _pig.WallAnimation( _mine.Walls.Span[index].Clip ).Count - 1 );
			static int Count( int t ) => (int)(((long)t * t) >> 27);
			for ( int e = Count( old ); e < Count( time ); e++ ) Fireball?.Invoke( index, e );
			if ( time == 65536 ) _exploding.RemoveAt( j );
			else _exploding[j] = (index, time);
		}
		for ( int k = 0; k < _active.Count; k++ )
		{
			var (front, time) = _active[k];
			int phase = States[front].Phase;
			int linked = _mine.Walls.Span[front].Linked;
			if ( phase == 2 )
			{
				time += delta;
				if ( time > 5 * 65536 ) { States[front].Phase = 3; time = 0; }
				_active[k] = (front, time);
				continue;
			}
			bool closing = phase == 3;
			if ( closing && Occupied?.Invoke( front ) == true ) continue;
			bool finished = false;
			for ( int part = 0; part < (linked >= 0 ? 2 : 1); part++ )
			{
				int i = part == 0 ? front : linked;
				var clip = _pig.WallAnimation( _mine.Walls.Span[i].Clip );
				if ( closing && part == 0 && time == 0 && clip.Close >= 0 ) Sound?.Invoke( i, clip.Close );
				time += delta;
				int frame = time / (clip.Duration / clip.Count);
				if ( closing ) frame = clip.Count - frame - 1;
				SetFrame( i, Math.Clamp( frame, 0, clip.Count - 1 ) );
				if ( !closing && frame > clip.Count / 2 )
				{
					States[i].Flags |= 2;
					States[_opposite[i]].Flags |= 2;
				}
				if ( closing && frame < clip.Count / 2 )
				{
					States[i].Flags &= ~2;
					States[_opposite[i]].Flags &= ~2;
				}
				if ( closing ) { Phase( i, frame <= 0 ? 0 : 3 ); finished |= frame <= 0; }
				else if ( frame >= clip.Count - 1 )
				{
					if ( (States[i].Flags & 16) == 0 ) finished = true;
					else Phase( i, 2 );
				}
			}
			if ( finished ) _active.RemoveAt( k );
			else _active[k] = (front, time);
		}
	}
}

using System;
using System.Buffers.Binary;
using System.Text;

namespace Descent;

/// <summary>
/// Reader for DESCENT.PIG. Layouts are from Descent-master MAIN/PIGGY.C (piggy_init) and MAIN/BM.C
/// (bm_read_all), with all struct sizes validated against the Steam PIG (24 robots, 78 polymodels,
/// robot_info sentinel 0xABCD at 486-byte stride). Structs are byte-packed little-endian.
/// </summary>
internal sealed partial class PigFile
{
	// Table capacities, from the headers named in each comment.
	const int MaxTextures = 800;          // BM.H
	const int MaxSounds = 250;            // SOUNDS.H
	const int MaxVClips = 70;             // VCLIP.H
	const int MaxEffects = 60;            // EFFECTS.H
	const int MaxWallAnims = 30;          // WALL.H
	const int MaxRobotTypes = 30;         // ROBOT.H
	const int MaxRobotJoints = 600;       // ROBOT.H
	const int MaxWeaponTypes = 30;        // WEAPON.H
	const int MaxPowerupTypes = 29;       // POWERUP.H
	const int MaxPolygonModels = 85;      // POLYOBJ.H (non-shareware build)
	const int MaxSubmodels = 10;          // POLYOBJ.H
	const int MaxGaugeBitmaps = 80;       // GAUGES.H
	const int MaxObjBitmaps = 210;        // BM.H

	// Packed struct sizes.
	const int TmapInfoSize = 26, VClipSize = 82, EClipSize = 130, WClipSize = 66;
	const int RobotInfoSize = 486, JointPosSize = 8, WeaponInfoSize = 115, PowerupInfoSize = 16;
	const int PolyModelSize = 734;
	const int BitmapHeaderSize = 17, SoundHeaderSize = 20;

	internal const byte TransparentIndex = 255;

	internal readonly record struct BitmapHeader( string Name, byte DFlags, int Width, int Height, byte Flags, int Offset, byte AverageColor = 0 )
	{
		internal bool IsAnimated => (DFlags & 64) != 0;
		internal int Frame => DFlags & 63;
		internal bool IsRle => (Flags & 8) != 0;
	}

	internal readonly record struct SoundHeader( string Name, int Length, int DataLength, int Offset );

	internal sealed class PolyModel
	{
		public int SubmodelCount, DataSize, DataOffset;
		public int[] SubmodelPointers = new int[MaxSubmodels];
		public float[] SubmodelRadii = new float[MaxSubmodels];
		public (float X, float Y, float Z)[] SubmodelOffsets = new (float, float, float)[MaxSubmodels];
		public byte[] SubmodelParents = new byte[MaxSubmodels];
		public (float X, float Y, float Z) Mins, Maxs;
		public float Radius;
		public int TextureCount, FirstTexture, SimplerModel;
	}

	internal readonly record struct Joint( int Part, int Pitch, int Bank, int Heading );
	internal sealed record Weapon( int Render, int Model, bool Persistent, int Flash, int FireSound,
		int RobotHit, int RobotSound, int WallHit, int WallSound, int Clip, bool Bounce, bool Homing,
		int Bitmap, float Blob, float FlashSize, float ImpactSize, float[] Strength, float[] Speed,
		float Mass, float Drag, float Thrust, float Ratio, float Lifetime, float DamageRadius );
	internal Joint[] Joints { get; private set; }
	internal Weapon[] Weapons { get; private set; }
	int _soundMap, _clips;
	internal int SoundIndex( int id ) => (uint)id < MaxSounds ? _file[_soundMap + id] : -1;
	internal float WeaponLight( int id ) => (uint)id < Weapons.Length ? Fix( I32( _weapons + 4 + WeaponInfoSize * id + 101 ) ) : 0;
	internal float ClipFrameTime( int id ) => (uint)id < MaxVClips ? Fix( I32( _clips + id * VClipSize + 8 ) ) : 0;
	internal float ClipLight( int id ) => (uint)id < MaxVClips ? Fix( I32( _clips + id * VClipSize + 78 ) ) : 0;
	internal bool ClipIsRod( int id ) => (uint)id < MaxVClips && (I32( _clips + id * VClipSize + 12 ) & 1) != 0;
	internal int ClipSound( int id ) => (uint)id < MaxVClips ? (short)U16( _clips + id * VClipSize + 16 ) : -1;
	internal (float Duration, int Count, int Bitmap) ClipFrame( int id, int frame )
	{
		if ( (uint)id >= MaxVClips ) return default;
		int p = _clips + id * VClipSize;
		int count = I32( p + 4 );
		return count is > 0 and <= 30 ? (Fix( I32( p ) ), count, U16( p + 18 + frame % count * 2 ) - 1) : default;
	}

	// MAIN/ROBOT.H jointpos and MAIN/WEAPON.H weapon_info, packed retail layout.
	void ReadJoints( int at )
	{
		int count = I32( at );
		if ( (uint)count > MaxRobotJoints ) throw new InvalidDataException( "Invalid joint count" );
		Joints = new Joint[count];
		for ( int i = 0, p = at + 4; i < count; i++, p += JointPosSize )
			Joints[i] = new( U16( p ), U16( p + 2 ), U16( p + 4 ), U16( p + 6 ) );
	}
	void ReadWeapons( int at )
	{
		int count = I32( at );
		if ( (uint)count > MaxWeaponTypes ) throw new InvalidDataException( "Invalid weapon count" );
		Weapons = new Weapon[count];
		float F( int p ) => Fix( I32( p ) );
		float[] Slots( int p ) => [F( p ), F( p + 4 ), F( p + 8 ), F( p + 12 ), F( p + 16 )];
		for ( int i = 0, p = at + 4; i < count; i++, p += WeaponInfoSize )
		{
			int B( int o ) => _file[p + o];
			Weapons[i] = new( B( 0 ), B( 1 ), B( 3 ) != 0, B( 4 ), (short)U16( p + 5 ),
				B( 7 ), (short)U16( p + 8 ), B( 10 ), (short)U16( p + 11 ), B( 15 ), B( 18 ) != 0,
				B( 19 ) != 0, U16( p + 31 ) - 1, F( p + 33 ), F( p + 37 ), F( p + 41 ),
				Slots( p + 45 ), Slots( p + 65 ), F( p + 85 ), F( p + 89 ), F( p + 93 ),
				F( p + 97 ), F( p + 105 ), F( p + 109 ) );
		}
	}

	readonly byte[] _file;
	readonly Func<Stream> _open;
	readonly int _payloadStart;
	readonly long _length;
	readonly int _pigDataStart;
	const int MaxBitmaps = 1800; // PIGGY.H (registered version)
	const int ModelCountOffset = 8 + (2 + TmapInfoSize) * MaxTextures + 2 * MaxSounds
		+ 4 + VClipSize * MaxVClips + 4 + EClipSize * MaxEffects + 4 + WClipSize * MaxWallAnims
		+ 4 + RobotInfoSize * MaxRobotTypes + 4 + JointPosSize * MaxRobotJoints
		+ 4 + WeaponInfoSize * MaxWeaponTypes + 4 + PowerupInfoSize * MaxPowerupTypes;

	internal List<BitmapHeader> Bitmaps { get; } = [];
	internal List<SoundHeader> Sounds { get; } = [];
	internal List<PolyModel> Models { get; } = [];
	internal List<RobotInfo> Robots { get; } = [];
	internal int RobotTypeCount { get; private set; }
	internal int RobotTableOffset { get; private set; }
	internal int ObjBitmapOffset { get; private set; }
	internal ushort[] ObjBitmaps { get; private set; }
	internal ushort[] ObjBitmapPointers { get; private set; }

	PigFile( Func<Stream> open, long length, byte[] tables, int directory, int payload )
	{
		_open = open;
		_length = length;
		_file = tables;
		_pigDataStart = directory;
		_payloadStart = payload;
	}

	/// <summary>16.16 fixed point to float (fix.h).</summary>
	static float Fix( int v ) => v / 65536f;
	int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( _file.AsSpan( at ) );
	int U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( _file.AsSpan( at ) );
	(float, float, float) Vec( int at ) => (Fix( I32( at ) ), Fix( I32( at + 4 ) ), Fix( I32( at + 8 ) ));

	static int ReadInt( Stream stream )
	{
		Span<byte> bytes = stackalloc byte[4];
		stream.ReadExactly( bytes );
		return BinaryPrimitives.ReadInt32LittleEndian( bytes );
	}

	// The retail writer puts sounds last. Probe the final sound extent to
	// detect incomplete downloads without walking all bitmap headers.
	internal static bool HasDirectory( Stream stream )
	{
		if ( !TryDirectory( stream, out int directory, out int size, out int sounds ) ) return false;
		if ( sounds == 0 ) return true;
		int start = directory + size;
		stream.Position = start - 12;
		int length = ReadInt( stream ), stored = ReadInt( stream ), offset = ReadInt( stream );
		long available = stream.Length - start - offset;
		return offset >= 0 && length >= 0 && stored >= 0 && length <= available && stored <= available;
	}

	static bool TryDirectory( Stream stream, out int directory, out int size, out int sounds )
	{
		directory = size = sounds = 0;
		if ( stream.Length < ModelCountOffset + 4 || stream.Length > int.MaxValue ) return false;
		directory = ReadInt( stream );
		if ( directory < ModelCountOffset + 4 || directory > stream.Length - 8 ) return false;
		stream.Position = directory;
		int bitmaps = ReadInt( stream );
		sounds = ReadInt( stream );
		if ( bitmaps is < 1 or > MaxBitmaps || sounds is < 0 or > MaxSounds ) return false;
		size = 8 + bitmaps * BitmapHeaderSize + sounds * SoundHeaderSize;
		return size < stream.Length - directory;
	}

	// BM.C stores model bytecode between the table blocks. Keep only metadata
	// in _file. Model offsets and _payloadStart always refer to the original stream.
	internal static PigFile Read( Func<Stream> open )
	{
		using var stream = open();
		if ( !TryDirectory( stream, out int directory, out int directorySize, out _ ) )
			throw new InvalidDataException( "Invalid PIG directory" );
		stream.Position = ModelCountOffset;
		int count = ReadInt( stream );
		if ( count is < 1 or > MaxPolygonModels ) throw new InvalidDataException( "Invalid model count" );
		int prefix = ModelCountOffset + 4 + count * PolyModelSize;
		const int objectBytes = 3040; // BM.C gauges through exit models
		const int maxTail = objectBytes + MaxBitmaps * 2;
		if ( prefix > directory - objectBytes ) throw new InvalidDataException( "Truncated PIG tables" );
		var tables = new byte[prefix + maxTail + directorySize];
		stream.Position = 0;
		stream.ReadExactly( tables.AsSpan( 0, prefix ) );
		long tail = prefix;
		for ( int i = 0; i < count; i++ )
		{
			int size = BinaryPrimitives.ReadInt32LittleEndian( tables.AsSpan( ModelCountOffset + 8 + i * PolyModelSize ) );
			if ( size <= 0 || size > directory - tail ) throw new InvalidDataException( "Invalid model size" );
			tail += size;
		}

		// Gauges through exit models take 3040 bytes, followed by the bitmap translation table.
		long remaining = directory - tail;
		if ( remaining < objectBytes || remaining > maxTail )
			throw new InvalidDataException( "Invalid PIG object tables" );
		int compactDirectory = prefix + (int)remaining;
		stream.Position = tail;
		stream.ReadExactly( tables.AsSpan( prefix, (int)remaining + directorySize ) );
		var pig = new PigFile( open, stream.Length, tables, compactDirectory, directory + directorySize );
		pig.ReadTables();
		pig.ReadDirectory();
		return pig;
	}

	void ReadTables()
	{
		if ( (uint)I32( 4 ) > MaxTextures ) throw new InvalidDataException( "Invalid texture count" );
		int p = 4;
		p += 4;                                          // NumTextures
		p += 2 * MaxTextures + TmapInfoSize * MaxTextures; // Textures, TmapInfo
		_soundMap = p;
		p += 2 * MaxSounds;                              // Sounds, AltSounds
		if ( (uint)I32( p ) > MaxVClips ) throw new InvalidDataException( "Invalid clip count" );
		_clips = p + 4;
		p += 4 + VClipSize * MaxVClips;                  // Num_vclips, Vclip
		if ( (uint)I32( p ) > MaxEffects ) throw new InvalidDataException( "Invalid effect count" );
		p += 4 + EClipSize * MaxEffects;                 // Num_effects, Effects
		if ( (uint)I32( p ) > MaxWallAnims ) throw new InvalidDataException( "Invalid wall animation count" );
		p += 4 + WClipSize * MaxWallAnims;               // Num_wall_anims, WallAnims

		RobotTypeCount = I32( p );
		if ( (uint)RobotTypeCount > MaxRobotTypes ) throw new InvalidDataException( "Invalid robot count" );
		RobotTableOffset = p + 4;
		for ( int i = 0; i < RobotTypeCount; i++ )
		{
			var robot = RobotInfo.Read( _file, RobotTableOffset + i * RobotInfoSize );
			if ( (uint)robot.GunCount > robot.GunPoints.Length ) throw new InvalidDataException( "Invalid gun count" );
			Robots.Add( robot );
		}
		p = RobotTableOffset + RobotInfoSize * MaxRobotTypes;
		ReadJoints( p );
		p += 4 + JointPosSize * MaxRobotJoints;          // N_robot_joints, Robot_joints
		_weapons = p;
		ReadWeapons( p );
		p += 4 + WeaponInfoSize * MaxWeaponTypes;        // N_weapon_types, Weapon_info
		_powerups = p;
		p += 4 + PowerupInfoSize * MaxPowerupTypes;      // N_powerup_types, Powerup_info

		int modelCount = I32( p );
		p += 4;
		int tableStart = p;
		p += modelCount * PolyModelSize;
		for ( int i = 0; i < modelCount; i++ )
		{
			int at = tableStart + i * PolyModelSize;
			var model = new PolyModel { SubmodelCount = I32( at ), DataSize = I32( at + 4 ) };
			if ( (uint)model.SubmodelCount > MaxSubmodels ) throw new InvalidDataException( "Invalid submodel count" );
			int q = at + 12; // skip n_models, model_data_size, model_data pointer
			for ( int s = 0; s < MaxSubmodels; s++ ) model.SubmodelPointers[s] = I32( q + s * 4 );
			q += MaxSubmodels * 4;
			for ( int s = 0; s < MaxSubmodels; s++ ) model.SubmodelOffsets[s] = Vec( q + s * 12 );
			q += MaxSubmodels * 12 * 3;                  // offsets, norms, points
			for ( int s = 0; s < MaxSubmodels; s++ ) model.SubmodelRadii[s] = Fix( I32( q + s * 4 ) );
			q += MaxSubmodels * 4;
			Array.Copy( _file, q, model.SubmodelParents, 0, MaxSubmodels );
			q += MaxSubmodels;
			q += MaxSubmodels * 12 * 2;                  // per-submodel mins, maxs
			model.Mins = Vec( q );
			model.Maxs = Vec( q + 12 );
			model.Radius = Fix( I32( q + 24 ) );
			model.TextureCount = _file[q + 28];
			model.FirstTexture = U16( q + 29 );
			model.SimplerModel = _file[q + 31];
			Models.Add( model );
		}

		int offset = p;
		foreach ( var model in Models )
		{
			model.DataOffset = offset;
			offset += model.DataSize;
			for ( int i = 0; i < model.SubmodelCount; i++ )
				if ( (uint)model.SubmodelPointers[i] >= model.DataSize )
					throw new InvalidDataException( "Invalid submodel pointer" );
		}

		p += 2 * MaxGaugeBitmaps + 8 * MaxPolygonModels; // Gauges, Dying_modelnums, Dead_modelnums
		ReadShip( p + 4 * MaxObjBitmaps );
		ObjBitmapOffset = p;
		ObjBitmaps = new ushort[MaxObjBitmaps];
		ObjBitmapPointers = new ushort[MaxObjBitmaps];
		for ( int i = 0; i < MaxObjBitmaps; i++ )
		{
			ObjBitmaps[i] = (ushort)U16( p + i * 2 );
			ObjBitmapPointers[i] = (ushort)U16( p + MaxObjBitmaps * 2 + i * 2 );
		}
	}

	void ReadDirectory()
	{
		int bitmapCount = I32( _pigDataStart ), soundCount = I32( _pigDataStart + 4 );
		int p = _pigDataStart + 8;
		for ( int i = 0; i < bitmapCount; i++, p += BitmapHeaderSize )
		{
			byte dflags = _file[p + 8];
			int width = _file[p + 9] + ((dflags & 128) != 0 ? 256 : 0);
			var bitmap = new BitmapHeader( Name( p ), dflags, width, _file[p + 10], _file[p + 11], I32( p + 13 ), _file[p + 12] );
			if ( width == 0 || bitmap.Height == 0 ) throw new InvalidDataException( bitmap.Name );
			CheckRange( bitmap.Offset, bitmap.IsRle ? 4 + bitmap.Height : width * bitmap.Height );
			Bitmaps.Add( bitmap );
		}
		for ( int i = 0; i < soundCount; i++, p += SoundHeaderSize )
		{
			var sound = new SoundHeader( Name( p ), I32( p + 8 ), I32( p + 12 ), I32( p + 16 ) );
			CheckRange( sound.Offset, sound.Length );
			CheckRange( sound.Offset, sound.DataLength );
			Sounds.Add( sound );
		}
	}

	string Name( int at )
	{
		int end = 0;
		while ( end < 8 && _file[at + end] != 0 )
		{
			if ( _file[at + end] is < 32 or > 126 or (byte)'/' or (byte)'\\' or (byte)':' )
				throw new InvalidDataException( "Invalid PIG asset name" );
			end++;
		}
		if ( end == 0 ) throw new InvalidDataException( "Empty PIG asset name" );
		return Encoding.ASCII.GetString( _file, at, end );
	}

	void CheckRange( int offset, int size )
	{
		if ( offset < 0 || size < 0 || size > _length - _payloadStart - offset )
			throw new InvalidDataException( "PIG entry outside archive" );
	}

	// Independent streams allow concurrent loads without a shared cursor or a
	// handle held across unmount. A resized archive requires a new directory.
	void CheckLength( Stream stream )
	{
		if ( stream.Length != _length ) throw new InvalidDataException( "PIG changed, remount required" );
	}

	byte[] ReadRange( int position, int size )
	{
		using var stream = _open();
		CheckLength( stream );
		stream.Position = position;
		var bytes = new byte[size];
		stream.ReadExactly( bytes );
		return bytes;
	}

	internal byte[] ReadModel( PolyModel model ) => ReadRange( model.DataOffset, model.DataSize );

	/// <summary>Decodes a bitmap to 8-bit palette indices (255 is transparent). Source: PIGGY.C piggy_bitmap_page_in, RLE.C.</summary>
	internal byte[] DecodeBitmap( BitmapHeader bitmap )
	{
		int w = bitmap.Width, h = bitmap.Height;
		int position = _payloadStart + bitmap.Offset;
		if ( !bitmap.IsRle ) return ReadRange( position, w * h );

		using var stream = _open();
		CheckLength( stream );
		stream.Position = position;
		int size = ReadInt( stream );
		// RLE.C stores one byte per row length, even for 320-wide images.
		if ( size < 4 + h || size > 4 + h * 256 ) throw new InvalidDataException( bitmap.Name );
		CheckRange( bitmap.Offset, size );
		var encoded = new byte[size - 4];
		stream.ReadExactly( encoded );
		var pixels = new byte[w * h];
		int data = h, end = encoded.Length;
		for ( int y = 0; y < h; y++ )
		{
			int limit = data + encoded[y], x = y * w;
			if ( limit <= data || limit > end || encoded[limit - 1] != 224 ) throw new InvalidDataException( bitmap.Name );
			while ( data < limit - 1 )
			{
				byte code = encoded[data++];
				int count = code < 224 ? 1 : code & 31;
				if ( count == 0 || x + count > (y + 1) * w || (code >= 224 && data >= limit - 1) )
					throw new InvalidDataException( bitmap.Name );
				pixels.AsSpan( x, count ).Fill( code < 224 ? code : encoded[data++] );
				x += count;
			}
			if ( x != (y + 1) * w ) throw new InvalidDataException( bitmap.Name );
			data = limit;
		}
		if ( data != end ) throw new InvalidDataException( bitmap.Name );
		return pixels;
	}

	/// <summary>Raw 8-bit unsigned PCM samples (11025 Hz). Source: PIGGY.C piggy_read_sounds.</summary>
	internal byte[] ReadSound( SoundHeader sound ) => ReadRange( _payloadStart + sound.Offset, sound.Length );
}

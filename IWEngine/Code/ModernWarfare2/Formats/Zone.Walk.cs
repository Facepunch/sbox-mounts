using System;
using System.IO;

namespace IWEngine.ModernWarfare2.Formats;

/// <summary>What the game numbers its assets by.</summary>
enum ZoneKind
{
	PhysPreset, PhysCollmap, XAnimParts, XModelSurfs, XModel, Material, PixelShader, VertexShader, VertexDecl, TechniqueSet, Image, Sound, SoundCurve, LoadedSound,
	ClipMapSp, ClipMap, ComWorld, GameWorldSp, GameWorldMp, MapEnts, FxWorld, GfxWorld, LightDef, UiMap, Font, MenuList, Menu, Localize, Weapon, SndDriverGlobals,
	Fx, ImpactFx, AiType, MpType, Character, XModelAlias, RawFile, StringTable, LeaderBoard, StructuredData, Tracer, Vehicle, AddonMapEnts
}

// What follows each structure in the file, in the order the game loads it
public sealed partial class Zone
{
	const int Grounds = 31, WeaponAnimations = 37, Techniques = 48, Plane = 20, TrackSegment = 72, PathNode = 168;

	int SizeOf( ZoneKind kind ) => kind switch
	{
		ZoneKind.PhysPreset => 56,
		ZoneKind.PhysCollmap => 88,
		ZoneKind.XAnimParts => 136,
		ZoneKind.XModelSurfs => 48,
		ZoneKind.XModel => 408,
		ZoneKind.Material => 120,
		ZoneKind.PixelShader or ZoneKind.VertexShader => 32,
		ZoneKind.VertexDecl => 176,
		ZoneKind.TechniqueSet => 408,
		ZoneKind.Image => 40,
		ZoneKind.Sound => 24,
		ZoneKind.SoundCurve => 144,
		ZoneKind.LoadedSound => 64,
		ZoneKind.ClipMap or ZoneKind.ClipMapSp => 512,
		ZoneKind.ComWorld => 24,
		ZoneKind.GameWorldSp => 112,
		ZoneKind.GameWorldMp => 16,
		ZoneKind.MapEnts => 88,
		ZoneKind.FxWorld => 176,
		ZoneKind.GfxWorld => 944,
		ZoneKind.LightDef => 32,
		ZoneKind.Font => 40,
		ZoneKind.MenuList => 24,
		ZoneKind.Menu => 488,
		ZoneKind.Localize => 16,
		ZoneKind.Weapon => 160,
		ZoneKind.Fx => 40,
		ZoneKind.ImpactFx => 16,
		ZoneKind.RawFile => 24,
		ZoneKind.StringTable => 24,
		ZoneKind.LeaderBoard => 32,
		ZoneKind.StructuredData => 24,
		ZoneKind.Tracer => 120,
		ZoneKind.Vehicle => 1008,
		ZoneKind.AddonMapEnts => 72,
		_ => throw new InvalidDataException( $"{Name}: unknown asset type {kind}" )
	};

	void Look( ZoneKind kind, ZonePtr p )
	{
		if ( kind != ZoneKind.Image && kind != ZoneKind.Menu ) Text( p );
		switch ( kind )
		{
			case ZoneKind.PhysPreset: Text( p.At( 32 ) ); break;
			case ZoneKind.PhysCollmap: Each( p.At( 16 ), 72, I32( p.At( 8 ) ), x => { if ( New( x, 4, 88 ) is { } brush ) LookBrushWrapper( brush ); } ); break;
			case ZoneKind.XAnimParts: LookAnimation( p ); break;
			case ZoneKind.XModel: LookModel( p ); break;
			case ZoneKind.Material: LookMaterial( p ); break;
			case ZoneKind.PixelShader or ZoneKind.VertexShader: New( p.At( 16 ), 4, U16( p.At( 24 ) ) * 4 ); break;
			case ZoneKind.TechniqueSet: for ( int i = 0; i < Techniques; i++ ) LookTechnique( p.At( 24 + i * Wide ) ); break;
			case ZoneKind.Image: LookImage( p ); break;
			case ZoneKind.Sound: Each( p.At( 8 ), 136, I32( p.At( 16 ) ), LookSound ); break;
			case ZoneKind.LoadedSound:
				Push( Temp );
				New( p.At( 56 ), 1, U32( p.At( 32 ) ) );
				// It's only there until the next one, so it has to be read now
				Assets.ReadRecording( p );
				Pop();
				break;
			case ZoneKind.ClipMap or ZoneKind.ClipMapSp: LookClip( p ); break;
			case ZoneKind.ComWorld: Each( p.At( 16 ), 72, I32( p.At( 12 ) ), x => Text( x.At( 64 ) ) ); break;
			case ZoneKind.GameWorldSp:
				LookPaths( p.At( 8 ) );
				Each( p.At( 88 ), TrackSegment, I32( p.At( 96 ) ), LookTrack );
				LookPanes( p.At( 104 ) );
				break;
			case ZoneKind.GameWorldMp: LookPanes( p.At( 8 ) ); break;
			case ZoneKind.MapEnts:
				New( p.At( 8 ), 1, I32( p.At( 16 ) ) );
				New( p.At( 32 ), 4, 8L * I32( p.At( 24 ) ) );
				New( p.At( 48 ), 4, 32L * I32( p.At( 40 ) ) );
				New( p.At( 64 ), 4, 20L * I32( p.At( 56 ) ) );
				Each( p.At( 72 ), 24, U8( p.At( 80 ) ), Text );
				break;
			case ZoneKind.AddonMapEnts:
				New( p.At( 8 ), 1, I32( p.At( 16 ) ) );
				New( p.At( 32 ), 4, 8L * I32( p.At( 24 ) ) );
				New( p.At( 48 ), 4, 32L * I32( p.At( 40 ) ) );
				New( p.At( 64 ), 4, 20L * I32( p.At( 56 ) ) );
				break;
			case ZoneKind.FxWorld: LookGlass( p.At( 8 ) ); break;
			case ZoneKind.GfxWorld: LookWorld( p ); break;
			case ZoneKind.LightDef: Asset( ZoneKind.Image, p.At( 8 ) ); break;
			case ZoneKind.Font:
				Asset( ZoneKind.Material, p.At( 16 ) );
				Asset( ZoneKind.Material, p.At( 24 ) );
				New( p.At( 32 ), 4, 24L * I32( p.At( 12 ) ) );
				break;
			case ZoneKind.MenuList: Each( p.At( 16 ), Wide, I32( p.At( 8 ) ), x => Asset( ZoneKind.Menu, x ) ); break;
			case ZoneKind.Menu: LookMenu( p ); break;
			case ZoneKind.Localize: Text( p.At( 8 ) ); break;
			case ZoneKind.Weapon: LookWeapon( p ); break;
			case ZoneKind.Fx: Each( p.At( 32 ), 288, I32( p.At( 20 ) ) + I32( p.At( 24 ) ) + I32( p.At( 28 ) ), LookElement ); break;
			case ZoneKind.ImpactFx: Each( p.At( 8 ), 280, 15, x => { for ( int i = 0; i < 35; i++ ) Asset( ZoneKind.Fx, x.At( i * Wide ) ); } ); break;
			case ZoneKind.RawFile: New( p.At( 16 ), 1, I32( p.At( 8 ) ) is > 0 and var packed ? packed : I32( p.At( 12 ) ) + 1 ); break;
			case ZoneKind.StringTable: Each( p.At( 16 ), 16, I32( p.At( 8 ) ) * I32( p.At( 12 ) ), Text ); break;
			case ZoneKind.LeaderBoard: Each( p.At( 24 ), 48, I32( p.At( 12 ) ), x => { Text( x ); Text( x.At( 24 ) ); } ); break;
			case ZoneKind.StructuredData: Each( p.At( 16 ), 88, I32( p.At( 8 ) ), LookStructured ); break;
			case ZoneKind.Tracer: Asset( ZoneKind.Material, p.At( 8 ) ); break;
			case ZoneKind.Vehicle: LookVehicle( p ); break;
		}
	}

	void LookPanes( ZonePtr slot )
	{
		if ( New( slot, 4, 144 ) is not { } glass ) return;
		New( glass, 4, 12L * I32( glass.At( 8 ) ) );
		Each( glass.At( 24 ), 24, I32( glass.At( 16 ) ), x => { Text( x ); New( x.At( 16 ), 2, U16( x.At( 10 ) ) * 2 ); } );
	}

	// The ways that people and cars take in the campaign

	void LookPaths( ZonePtr p )
	{
		int nodes = I32( p );
		Each( p.At( 8 ), PathNode, nodes, x => New( x.At( 64 ), 4, 12L * U16( x.At( 56 ) ) ) );
		Reserve( p.At( 16 ), 16, 16L * nodes );
		New( p.At( 32 ), 2, 2L * nodes );
		New( p.At( 40 ), 2, 2L * nodes );
		New( p.At( 56 ), 1, I32( p.At( 48 ) ) );
		Each( p.At( 72 ), 24, I32( p.At( 64 ) ), LookPathTree );
	}

	void LookPathTree( ZonePtr p )
	{
		if ( I32( p ) < 0 ) New( p.At( 16 ), 2, 2L * I32( p.At( 8 ) ) );
		else for ( int i = 0; i < 2; i++ ) if ( New( p.At( 8 + i * Wide ), 4, 24 ) is { } part ) LookPathTree( part );
	}

	void LookTrack( ZonePtr p )
	{
		Text( p );
		Each( p.At( 8 ), 72, I32( p.At( 16 ) ), x => New( x.At( 56 ), 4, 12L * I32( x.At( 64 ) ) ) );
		for ( int i = 0; i < 2; i++ )
			Each( p.At( 24 + i * 16 ), Wide, I32( p.At( 32 + i * 16 ) ), x => { if ( New( x, 4, TrackSegment ) is { } other ) LookTrack( other ); } );
	}

	void LookBrushWrapper( ZonePtr p )
	{
		int sides = U16( p.At( 24 ) );
		Each( p.At( 32 ), 16, sides, x => New( x, 4, Plane ) );
		New( p.At( 40 ), 1, I32( p.At( 72 ) ) );
		New( p.At( 80 ), 4, Plane * sides );
	}

	void LookStructured( ZonePtr p )
	{
		Each( p.At( 16 ), 16, I32( p.At( 8 ) ), x => Each( x.At( 8 ), 16, I32( x ), Text ) );
		Each( p.At( 32 ), 24, I32( p.At( 24 ) ), x => Each( x.At( 8 ), 24, I32( x ), Text ) );
		New( p.At( 48 ), 4, 16L * I32( p.At( 40 ) ) );
		New( p.At( 64 ), 4, 16L * I32( p.At( 56 ) ) );
	}

	// Models and what they are made of

	void LookAnimation( ZonePtr p )
	{
		int frames = U16( p.At( 18 ) ), wide = frames < 256 ? 1 : 2;
		New( p.At( 56 ), 2, U8( p.At( 30 ) ) * 2 );
		New( p.At( 120 ), 4, U8( p.At( 31 ) ) * 8 );
		if ( New( p.At( 128 ), 4, 24 ) is { } delta )
		{
			if ( IsNew( delta, out var alias ) )
			{
				var move = Load( 4, 8 );
				Settle( delta, alias, move );
				int count = U16( move );
				if ( count == 0 ) Load( 4, 12 );
				else
				{
					var keys = Load( 4, 32 );
					Load( wide, wide * (count + 1) );
					bool small = U8( move.At( 2 ) ) != 0;
					New( keys.At( 24 ), small ? 1 : 4, (small ? 3 : 6) * (count + 1) );
				}
			}
			LookTurns( delta.At( 8 ), wide, 4 );
			LookTurns( delta.At( 16 ), wide, 8 );
		}
		New( p.At( 64 ), 1, U16( p.At( 8 ) ) );
		New( p.At( 72 ), 2, U16( p.At( 10 ) ) * 2 );
		New( p.At( 80 ), 4, U16( p.At( 12 ) ) * 4 );
		New( p.At( 88 ), 2, U32( p.At( 36 ) ) * 2 );
		New( p.At( 96 ), 1, U16( p.At( 14 ) ) );
		New( p.At( 104 ), 4, U16( p.At( 16 ) ) * 4 );
		New( p.At( 112 ), wide, U32( p.At( 40 ) ) * wide );
	}

	void LookTurns( ZonePtr slot, int wide, int size )
	{
		if ( !IsNew( slot, out var alias ) ) return;
		var turn = Load( 4, 8 );
		Settle( slot, alias, turn );
		int count = U16( turn );
		if ( count == 0 )
		{
			Load( 2, size );
			return;
		}
		var keys = Load( 4, 8 );
		Load( wide, wide * (count + 1) );
		New( keys, 4, size * (count + 1) );
	}

	void LookModel( ZonePtr p )
	{
		int bones = U8( p.At( 8 ) ), children = Math.Max( 0, bones - U8( p.At( 9 ) ) ), surfaces = U8( p.At( 10 ) );
		New( p.At( 40 ), 2, bones * 2 );
		New( p.At( 48 ), 1, children );
		New( p.At( 56 ), 2, children * 8 );
		New( p.At( 64 ), 4, children * 12 );
		New( p.At( 72 ), 1, bones );
		New( p.At( 80 ), 4, bones * 32 );
		Each( p.At( 88 ), Wide, surfaces, x => Asset( ZoneKind.Material, x ) );
		for ( int i = 0; i < 4; i++ )
		{
			var level = p.At( 96 + i * 56 );
			_surfaces = U16( level.At( 4 ) );
			LookSurfaces( level.At( 8 ) );
		}
		Each( p.At( 328 ), 48, I32( p.At( 336 ) ), x => New( x, 4, 48L * I32( x.At( 8 ) ) ) );
		New( p.At( 344 ), 4, bones * 28 );
		Asset( ZoneKind.PhysPreset, p.At( 392 ) );
		Asset( ZoneKind.PhysCollmap, p.At( 400 ) );
	}

	int _surfaces;

	/// <summary>The triangles for one distance. Models can share them, so what they are is noted like an asset.</summary>
	void LookSurfaces( ZonePtr slot )
	{
		Push( Temp );
		ulong raw = U64( slot );
		object found = null;
		if ( IsNew( slot, out var alias ) )
		{
			var at = Load( 4, SizeOf( ZoneKind.XModelSurfs ) );
			Push( Virtual );
			Text( at );
			Each( at.At( 8 ), 88, _surfaces, LookSurface );
			Pop();
			found = Assets.ReadSurfaces( at, _surfaces );
			Settle( slot, alias, at );
			if ( alias is { } shared ) _assetAtAlias[shared] = found;
		}
		else if ( raw != 0 && !_assetAtAlias.TryGetValue( Decode( raw ), out found ) ) _assetAtSlot.TryGetValue( Decode( raw ), out found );
		_assetAtSlot[slot] = found;
		Pop();
	}

	void LookSurface( ZonePtr p )
	{
		int weights = 0;
		for ( int i = 0; i < 4; i++ ) weights += U16( p.At( 24 + i * 2 ) ) * (i * 2 + 1);
		New( p.At( 32 ), 2, weights * 2 );
		Push( Vertex );
		New( p.At( 40 ), 16, U16( p.At( 2 ) ) * 32 );
		Pop();
		Each( p.At( 56 ), 16, I32( p.At( 48 ) ), x =>
		{
			if ( New( x.At( 8 ), 4, 56 ) is not { } tree ) return;
			New( tree.At( 32 ), 16, 16L * I32( tree.At( 24 ) ) );
			New( tree.At( 48 ), 2, 2L * I32( tree.At( 40 ) ) );
		} );
		Push( Index );
		New( p.At( 16 ), 16, U16( p.At( 4 ) ) * 6 );
		Pop();
	}

	void LookMaterial( ZonePtr p )
	{
		const int water = 11;
		Asset( ZoneKind.TechniqueSet, p.At( 88 ) );
		Each( p.At( 96 ), 16, U8( p.At( 80 ) ), x =>
		{
			if ( U8( x.At( 7 ) ) != water ) Asset( ZoneKind.Image, x.At( 8 ) );
			else if ( New( x.At( 8 ), 4, 96 ) is { } waves )
			{
				long size = 4L * I32( waves.At( 32 ) ) * I32( waves.At( 36 ) );
				for ( int i = 0; i < 3; i++ ) New( waves.At( 8 + i * Wide ), 4, size );
				Asset( ZoneKind.Image, waves.At( 88 ) );
			}
		} );
		New( p.At( 104 ), 16, U8( p.At( 81 ) ) * 32 );
		New( p.At( 112 ), 4, U8( p.At( 82 ) ) * 8 );
	}

	void LookTechnique( ZonePtr slot )
	{
		if ( New( slot, 4, 16 ) is not { } technique ) return;
		int count = U16( technique.At( 10 ) );
		var passes = Load( 1, 40 * count );
		for ( int i = 0; i < count; i++ )
		{
			var pass = passes.At( i * 40 );
			Asset( ZoneKind.VertexDecl, pass );
			Asset( ZoneKind.VertexShader, pass.At( 8 ) );
			Asset( ZoneKind.PixelShader, pass.At( 16 ) );
			Each( pass.At( 32 ), 16, U8( pass.At( 24 ) ) + U8( pass.At( 25 ) ) + U8( pass.At( 26 ) ), x => { if ( U16( x ) is 1 or 7 ) New( x.At( 8 ), 4, 16 ); } );
		}
		Text( technique );
	}

	void LookImage( ZonePtr p )
	{
		Text( p.At( 32 ) );
		Push( Temp );
		if ( IsNew( p, out var alias ) )
		{
			var head = Load( 4, 16 );
			Load( 1, U32( head.At( 12 ) ) );
			Settle( p, alias, head );
		}
		Pop();
	}

	void LookSound( ZonePtr p )
	{
		for ( int i = 0; i < 5; i++ ) Text( p.At( i * Wide ) );
		if ( New( p.At( 40 ), 4, 24 ) is { } file )
		{
			if ( U8( file ) == 1 ) Asset( ZoneKind.LoadedSound, file.At( 8 ) );
			else
			{
				Text( file.At( 8 ) );
				Text( file.At( 16 ) );
			}
		}
		Asset( ZoneKind.SoundCurve, p.At( 104 ) );
		if ( New( p.At( 128 ), 4, 80 ) is not { } speakers ) return;
		Text( speakers.At( 8 ) );
		for ( int i = 0; i < 4; i++ ) New( speakers.At( 24 + i * 16 ), 4, 8 * U8( speakers.At( 16 + i * 16 ) ) );
	}

	void LookElement( ZonePtr p )
	{
		int shape = U8( p.At( 176 ) ), visuals = U8( p.At( 177 ) );
		New( p.At( 184 ), 4, 96 * (U8( p.At( 178 ) ) + 1) );
		New( p.At( 192 ), 4, 48 * (U8( p.At( 179 ) ) + 1) );
		if ( shape == 11 ) Each( p.At( 200 ), 16, visuals, x => { Asset( ZoneKind.Material, x ); Asset( ZoneKind.Material, x.At( 8 ) ); } );
		else if ( visuals > 1 ) Each( p.At( 200 ), Wide, visuals, Visual );
		else Visual( p.At( 200 ) );
		for ( int i = 0; i < 3; i++ ) Text( p.At( 232 + i * Wide ) );
		if ( shape == 3 )
		{
			if ( New( p.At( 272 ), 4, 48 ) is not { } trail ) return;
			New( trail.At( 24 ), 4, 20L * I32( trail.At( 20 ) ) );
			New( trail.At( 40 ), 2, 2L * I32( trail.At( 32 ) ) );
		}
		else if ( shape == 6 ) New( p.At( 272 ), 4, 52 );
		else New( p.At( 272 ), 1, 1 );

		void Visual( ZonePtr x )
		{
			if ( shape <= 6 ) Asset( ZoneKind.Material, x );
			else if ( shape == 7 ) Asset( ZoneKind.XModel, x );
			else if ( shape is 10 or 12 ) Text( x );
		}
	}

	// Weapons and vehicles

	/// <summary>A sound is a pointer to its name.</summary>
	void SoundName( ZonePtr slot )
	{
		if ( New( slot, 4, Wide ) is { } name ) Text( name );
	}

	void LookWeapon( ZonePtr p )
	{
		int first = U16( p.At( 132 ) ), second = U16( p.At( 134 ) );
		if ( New( p.At( 8 ), 4, 2192 ) is { } body ) LookWeaponBody( body, first, second );
		Text( p.At( 16 ) );
		New( p.At( 24 ), 2, 64 );
		Each( p.At( 32 ), Wide, WeaponAnimations, Text );
		Text( p.At( 80 ) );
		Asset( ZoneKind.Material, p.At( 96 ) );
		Asset( ZoneKind.Material, p.At( 104 ) );
		New( p.At( 136 ), 4, first * 8 );
		New( p.At( 144 ), 4, second * 8 );
	}

	void LookWeaponBody( ZonePtr p, int first, int second )
	{
		void Models( int at ) => Each( p.At( at ), Wide, 16, x => Asset( ZoneKind.XModel, x ) );
		void Many( ZoneKind kind, params ReadOnlySpan<int> places ) { foreach ( int at in places ) Asset( kind, p.At( at ) ); }
		void Texts( params ReadOnlySpan<int> places ) { foreach ( int at in places ) Text( p.At( at ) ); }

		Text( p );
		Models( 8 );
		Asset( ZoneKind.XModel, p.At( 16 ) );
		Each( p.At( 24 ), Wide, WeaponAnimations, Text );
		Each( p.At( 32 ), Wide, WeaponAnimations, Text );
		Text( p.At( 40 ) );
		for ( int at = 48; at <= 72; at += Wide ) New( p.At( at ), 2, 32 );
		Many( ZoneKind.Fx, 112, 120 );
		for ( int at = 128; at <= 496; at += Wide ) SoundName( p.At( at ) );
		Each( p.At( 504 ), Wide, Grounds, SoundName );
		Many( ZoneKind.Fx, 512, 520, 528, 536 );
		Many( ZoneKind.Material, 544, 552 );
		Models( 736 );
		Many( ZoneKind.XModel, 744, 752, 760, 768 );
		Many( ZoneKind.Material, 776, 792, 808 );
		Texts( 832, 848, 872 );
		Many( ZoneKind.Material, 1104, 1112, 1120, 1128 );
		Asset( ZoneKind.PhysCollmap, p.At( 1312 ) );
		Asset( ZoneKind.XModel, p.At( 1408 ) );
		Many( ZoneKind.Fx, 1424, 1432 );
		SoundName( p.At( 1440 ) );
		SoundName( p.At( 1448 ) );
		New( p.At( 1472 ), 4, Grounds * 4 );
		New( p.At( 1480 ), 4, Grounds * 4 );
		Many( ZoneKind.Fx, 1488, 1496, 1528 );
		SoundName( p.At( 1536 ) );
		Text( p.At( 1696 ) );
		New( p.At( 1712 ), 4, first * 8 );
		Text( p.At( 1704 ) );
		New( p.At( 1720 ), 4, second * 8 );
		Texts( 1808, 1816, 1856 );
		New( p.At( 1904 ), 4, 80 );
		Texts( 1912, 1920 );
		Asset( ZoneKind.Tracer, p.At( 1928 ) );
		SoundName( p.At( 1960 ) );
		Asset( ZoneKind.Fx, p.At( 1968 ) );
		Text( p.At( 1976 ) );
		SoundName( p.At( 2000 ) );
		for ( int at = 2008; at <= 2080; at += Wide ) SoundName( p.At( at ) );
	}

	void LookVehicle( ZonePtr p )
	{
		Text( p.At( 16 ) );
		Text( p.At( 192 ) );
		Asset( ZoneKind.PhysPreset, p.At( 200 ) );
		Text( p.At( 208 ) );
		Text( p.At( 448 ) );
		Asset( ZoneKind.Weapon, p.At( 456 ) );
		SoundName( p.At( 488 ) );
		SoundName( p.At( 496 ) );
		Asset( ZoneKind.Material, p.At( 536 ) );
		Asset( ZoneKind.Material, p.At( 544 ) );
		foreach ( int at in (ReadOnlySpan<int>)[560, 568, 576, 584, 600, 616, 624, 632, 640, 656, 672, 688, 704, 720] ) SoundName( p.At( at ) );
		Text( p.At( 736 ) );
		for ( int i = 0; i < Grounds; i++ ) SoundName( p.At( 744 + i * Wide ) );
	}
}

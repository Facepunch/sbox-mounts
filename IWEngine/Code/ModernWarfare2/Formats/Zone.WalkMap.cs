using System;

namespace IWEngine.ModernWarfare2.Formats;

// What follows the structures of levels and menus in the file, in the order the game loads it
public sealed partial class Zone
{
	void LookClip( ZonePtr p )
	{
		New( p.At( 16 ), 4, (long)Plane * I32( p.At( 12 ) ) );
		Each( p.At( 32 ), 80, I32( p.At( 24 ) ), x => Asset( ZoneKind.XModel, x ) );
		Each( p.At( 48 ), 16, I32( p.At( 40 ) ), Text );
		Each( p.At( 64 ), 16, I32( p.At( 56 ) ), x => New( x, 4, Plane ) );
		New( p.At( 80 ), 1, I32( p.At( 72 ) ) );
		Each( p.At( 96 ), 16, I32( p.At( 88 ) ), x => New( x, 4, Plane ) );
		New( p.At( 112 ), 4, 40L * I32( p.At( 104 ) ) );
		New( p.At( 144 ), 2, 2L * I32( p.At( 136 ) ) );
		Each( p.At( 128 ), 24, I32( p.At( 120 ) ), x => { if ( (short)U16( x.At( 2 ) ) is > 0 and var count ) New( x.At( 8 ), 2, count * 2 ); } );
		New( p.At( 160 ), 4, 4L * I32( p.At( 152 ) ) );
		New( p.At( 176 ), 4, 12L * I32( p.At( 168 ) ) );
		int corners = 3 * I32( p.At( 184 ) );
		New( p.At( 192 ), 2, 2L * corners );
		New( p.At( 200 ), 1, (corners + 31) / 32 * 4 );
		New( p.At( 216 ), 4, 28L * I32( p.At( 208 ) ) );
		Each( p.At( 232 ), 16, I32( p.At( 224 ) ), x => New( x.At( 8 ), 4, 28 ) );
		New( p.At( 248 ), 16, 32L * I32( p.At( 240 ) ) );
		New( p.At( 264 ), 4, 68L * I32( p.At( 256 ) ) );
		int brushes = U16( p.At( 272 ) );
		Each( p.At( 280 ), 48, brushes, x => { New( x.At( 8 ), 4, 16 ); New( x.At( 16 ), 1, 1 ); }, 128 );
		New( p.At( 288 ), 128, 24 * brushes );
		New( p.At( 296 ), 4, 4 * brushes );
		New( p.At( 320 ), 4, 28 * U16( p.At( 312 ) ) );
		Asset( ZoneKind.MapEnts, p.At( 304 ) );
		for ( int i = 0; i < 2; i++ )
			Each( p.At( 336 + i * Wide ), 112, U16( p.At( 328 + i * 2 ) ), x =>
			{
				Asset( ZoneKind.XModel, x.At( 32 ) );
				Asset( ZoneKind.Fx, x.At( 48 ) );
				Asset( ZoneKind.PhysPreset, x.At( 56 ) );
			} );
		foreach ( var (at, size) in ((int, int)[])[(352, 32), (368, 16), (384, 20)] )
			for ( int i = 0; i < 2; i++ ) Reserve( p.At( at + i * Wide ), 4, size * U16( p.At( 328 + i * 2 ) ) );
	}

	void LookGlass( ZonePtr p )
	{
		int most = I32( p.At( 12 ) ), words = I32( p.At( 16 ) ), first = I32( p.At( 20 ) );
		Each( p.At( 48 ), 48, I32( p.At( 8 ) ), x =>
		{
			Asset( ZoneKind.PhysPreset, x.At( 40 ) );
			Asset( ZoneKind.Material, x.At( 24 ) );
			Asset( ZoneKind.Material, x.At( 32 ) );
		} );
		Reserve( p.At( 56 ), 4, 32L * most );
		Reserve( p.At( 64 ), 4, 32L * most );
		Reserve( p.At( 72 ), 4, 48L * most );
		Reserve( p.At( 80 ), 4, 4L * I32( p.At( 36 ) ) );
		Reserve( p.At( 88 ), 4, 4L * words );
		Reserve( p.At( 96 ), 4, 4L * words * I32( p.At( 24 ) ) );
		Reserve( p.At( 104 ), 16, (most + 15) / 16 * 16 );
		Reserve( p.At( 112 ), 4, 12L * most );
		Reserve( p.At( 120 ), 16, (most + 3) / 4 * 16 );
		New( p.At( 128 ), 2, 2 * first );
		New( p.At( 136 ), 4, 52 * first );
		New( p.At( 144 ), 4, 4L * I32( p.At( 44 ) ) );
	}

	void LookWorld( ZonePtr p )
	{
		int surfaces = I32( p.At( 24 ) ), lights = I32( p.At( 44 ) ), cells = I32( p.At( 64 ) );
		Text( p.At( 8 ) );
		Each( p.At( 32 ), 32, I32( p.At( 28 ) ), x => { New( x.At( 8 ), 4, 4L * I32( x ) ); Asset( ZoneKind.Image, x.At( 16 ) ); } );
		New( p.At( 72 ), 4, (long)Plane * I32( p.At( 16 ) ) );
		New( p.At( 80 ), 2, 2L * I32( p.At( 20 ) ) );
		Reserve( p.At( 88 ), 4, 2048L * cells );
		New( p.At( 96 ), 4, 4 * cells );
		if ( New( p.At( 104 ), 128, Wide * cells ) is { } trees )
			for ( int i = 0; i < cells; i++ )
				Each( trees.At( i * Wide ), 56, Pointer( p.At( 96 ) ) is { } counts ? I32( counts.At( i * 4 ) ) : 0, x => New( x.At( 40 ), 2, 2 * U16( x.At( 34 ) ) ) );
		Each( p.At( 112 ), 56, cells, x =>
		{
			Each( x.At( 32 ), 80, I32( x.At( 24 ) ), y => New( y.At( 40 ), 4, 12 * U8( y.At( 50 ) ) ) );
			New( x.At( 48 ), 1, U8( x.At( 40 ) ) );
		} );
		LookWorldLook( p.At( 120 ) );

		// The grid of light
		var grid = p.At( 264 );
		int axis = I32( grid.At( 20 ) );
		New( grid.At( 32 ), 2, axis is >= 0 and < 3 ? 2 * (U16( grid.At( 14 + axis * 2 ) ) - U16( grid.At( 8 + axis * 2 ) ) + 1) : 0 );
		New( grid.At( 48 ), 1, I32( grid.At( 40 ) ) );
		New( grid.At( 64 ), 4, 4L * I32( grid.At( 56 ) ) );
		New( grid.At( 80 ), 4, 168L * I32( grid.At( 72 ) ) );

		New( p.At( 360 ), 4, 60L * I32( p.At( 352 ) ) );
		Each( p.At( 400 ), 16, I32( p.At( 396 ) ), x => Asset( ZoneKind.Material, x ) );
		Asset( ZoneKind.Material, p.At( 416 ) );
		Asset( ZoneKind.Material, p.At( 424 ) );
		Asset( ZoneKind.Image, p.At( 584 ) );

		var moving = p.At( 840 );
		int models = I32( moving.At( 8 ) ), brushes = I32( moving.At( 12 ) ), words = (cells + 31) / 32, own = Math.Max( 0, lights - I32( p.At( 40 ) ) - 1 );
		Reserve( p.At( 592 ), 4, 4L * cells * words );
		Reserve( p.At( 600 ), 4, 4L * words );
		Reserve( p.At( 608 ), 4, 6L * models );
		Reserve( p.At( 616 ), 4, 4L * brushes );
		Reserve( p.At( 624 ), 4, 32768L * own );
		Reserve( p.At( 632 ), 4, 4L * models * own );
		Reserve( p.At( 640 ), 4, 4L * brushes * own );
		Reserve( p.At( 648 ), 1, models );
		Each( p.At( 656 ), 24, lights, x => { New( x.At( 8 ), 2, 2 * U16( x ) ); New( x.At( 16 ), 2, 2 * U16( x.At( 2 ) ) ); } );
		Each( p.At( 664 ), 16, lights, x => Each( x.At( 8 ), 88, I32( x ), y => New( y.At( 80 ), 4, 20L * I32( y.At( 72 ) ) ) ) );

		// What stands still, and what can be seen of it
		var still = p.At( 672 );
		int things = I32( still ), walls = I32( still.At( 4 ) );
		for ( int i = 0; i < 3; i++ ) Reserve( still.At( 56 + i * Wide ), 1, things );
		for ( int i = 0; i < 3; i++ ) Reserve( still.At( 80 + i * Wide ), 1, walls );
		New( still.At( 104 ), 2, 2L * (walls + I32( still.At( 8 ) )) );
		New( still.At( 112 ), 4, 36L * things );
		Each( still.At( 120 ), 32, surfaces, x => Asset( ZoneKind.Material, x.At( 16 ) ) );
		New( still.At( 128 ), 4, 24L * surfaces );
		Each( still.At( 136 ), 88, things, x => Asset( ZoneKind.XModel, x.At( 56 ) ) );
		Reserve( still.At( 144 ), 8, 8L * surfaces );
		Reserve( still.At( 152 ), 128, 4L * I32( still.At( 48 ) ) );

		for ( int i = 0; i < 2; i++ ) Reserve( moving.At( 16 + i * Wide ), 4, 4L * I32( moving.At( i * 4 ) ) * cells );
		for ( int i = 0; i < 6; i++ ) Reserve( moving.At( 32 + i * Wide ), 16, 32L * I32( moving.At( i / 3 * 4 ) ) );
		New( p.At( 928 ), 4, 56L * I32( p.At( 924 ) ) );
	}

	void LookWorldLook( ZonePtr p )
	{
		int probes = I32( p ), sheets = I32( p.At( 32 ) );
		Each( p.At( 8 ), Wide, probes, x => Asset( ZoneKind.Image, x ) );
		New( p.At( 16 ), 4, 12 * probes );
		Reserve( p.At( 24 ), 4, Wide * probes );
		Each( p.At( 40 ), 16, sheets, x => { Asset( ZoneKind.Image, x ); Asset( ZoneKind.Image, x.At( 8 ) ); } );
		Reserve( p.At( 48 ), 4, Wide * sheets );
		Reserve( p.At( 56 ), 4, Wide * sheets );
		Asset( ZoneKind.Image, p.At( 64 ) );
		Asset( ZoneKind.Image, p.At( 72 ) );
		New( p.At( 88 ), 4, 44L * I32( p.At( 80 ) ) );
		New( p.At( 112 ), 1, I32( p.At( 104 ) ) );
		New( p.At( 136 ), 2, 2L * I32( p.At( 128 ) ) );
	}

	// Menus. Nothing of them is kept, but other things come after them

	void LookMenu( ZonePtr p )
	{
		LookSupport( p.At( 480 ) );
		LookWindow( p );
		Text( p.At( 176 ) );
		foreach ( int at in (ReadOnlySpan<int>)[224, 240, 232, 248] ) LookHandlers( p.At( at ) );
		LookKeys( p.At( 256 ) );
		LookStatement( p.At( 264 ) );
		Text( p.At( 272 ) );
		Text( p.At( 280 ) );
		for ( int i = 0; i < 6; i++ ) LookStatement( p.At( 312 + i * Wide ) );
		Each( p.At( 360 ), Wide, I32( p.At( 188 ) ), x => { if ( New( x, 4, 488 ) is { } item ) LookItem( item ); } );
	}

	void LookWindow( ZonePtr p )
	{
		Text( p );
		Text( p.At( 48 ) );
		Asset( ZoneKind.Material, p.At( 168 ) );
	}

	void LookSupport( ZonePtr slot )
	{
		if ( New( slot, 4, 48 ) is not { } p ) return;
		Each( p.At( 8 ), Wide, I32( p ), LookStatement );
		Each( p.At( 24 ), Wide, I32( p.At( 16 ) ), x => { if ( New( x, 4, 16 ) is { } setting ) Text( setting.At( 8 ) ); } );
		Each( p.At( 40 ), Wide, I32( p.At( 32 ) ), Text );
	}

	void LookStatement( ZonePtr slot )
	{
		if ( New( slot, 4, 48 ) is not { } p ) return;
		Each( p.At( 8 ), 24, I32( p ), x =>
		{
			if ( U8( x ) != 1 ) return;
			if ( U8( x.At( 8 ) ) == 2 ) Text( x.At( 16 ) );
			else if ( U8( x.At( 8 ) ) == 3 ) LookStatement( x.At( 16 ) );
		} );
		LookSupport( p.At( 16 ) );
	}

	void LookHandlers( ZonePtr slot )
	{
		if ( New( slot, 4, 16 ) is not { } p ) return;
		Each( p.At( 8 ), Wide, I32( p ), x =>
		{
			if ( New( x, 4, 16 ) is not { } handler ) return;
			switch ( U8( handler.At( 8 ) ) )
			{
				case 0: Text( handler ); break;
				case 1:
					if ( New( handler, 4, 16 ) is not { } branch ) break;
					LookStatement( branch.At( 8 ) );
					LookHandlers( branch );
					break;
				case 2: LookHandlers( handler ); break;
				case >= 3 and <= 6:
					if ( New( handler, 4, 16 ) is not { } local ) break;
					Text( local );
					LookStatement( local.At( 8 ) );
					break;
			}
		} );
	}

	void LookKeys( ZonePtr slot )
	{
		while ( New( slot, 4, 24 ) is { } key )
		{
			LookHandlers( key.At( 8 ) );
			slot = key.At( 16 );
		}
	}

	void LookItem( ZonePtr p )
	{
		int type = I32( p.At( 196 ) );
		LookWindow( p );
		Text( p.At( 240 ) );
		for ( int i = 0; i < 8; i++ ) LookHandlers( p.At( 264 + i * Wide ) );
		Text( p.At( 328 ) );
		Text( p.At( 336 ) );
		LookKeys( p.At( 344 ) );
		Text( p.At( 352 ) );
		Text( p.At( 360 ) );
		Asset( ZoneKind.Sound, p.At( 376 ) );
		var data = p.At( 392 );
		if ( type == 6 )
		{
			if ( New( data, 4, 336 ) is { } list )
			{
				LookHandlers( list.At( 288 ) );
				Asset( ZoneKind.Material, list.At( 328 ) );
			}
		}
		else if ( type is 0 or 4 or 9 or 10 or 11 or 14 or 16 or 17 or 18 or 22 or 23 ) New( data, 4, 32 );
		else if ( type == 12 )
		{
			if ( New( data, 4, 648 ) is { } choices ) for ( int i = 0; i < 64; i++ ) Text( choices.At( i * Wide ) );
		}
		else if ( type == 13 ) Text( data );
		else if ( type == 20 ) New( data, 4, 28 );
		else if ( type == 21 ) New( data, 4, 4 );
		Each( p.At( 408 ), 16, I32( p.At( 404 ) ), x => LookStatement( x.At( 8 ) ) );
		for ( int i = 0; i < 4; i++ ) LookStatement( p.At( 416 + i * Wide ) );
	}
}

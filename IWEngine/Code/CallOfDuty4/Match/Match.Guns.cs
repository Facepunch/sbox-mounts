using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

/// <summary>Letters that Sandbox has no plans for.</summary>
public enum GunMenuKey { K, I, J, L, M, O, P, Y }

// Attachments and camouflage for the gun in one's hands, outside of matches
public sealed partial class Match
{
	[ConVar( "cod4.my_gun_key", ConVarFlags.Saved, Help = "The key that opens the menu with attachments and camouflage for the Call of Duty 4 gun in your hands." )]
	public static GunMenuKey OpensGuns { get; set; } = GunMenuKey.K;

	[ConVar( "cod4.many_extras", ConVarFlags.Saved, Help = "Put as many attachments on a gun as fit together, outside of matches." )]
	public static bool ManyExtras { get; set; }

	const float GunListTop = 72, GunListEdge = 6, GunHintTime = 6;
	const string ManyId = "many";

	GameObject _gunScreen;
	int _gunChoice;
	Vector2 _gunMouse;
	int _gunWay;
	bool _gunAgrees;
	static bool _hinted;
	RealTimeUntil _hintEnds;

	bool IsGunMenuOpen => _gunScreen.IsValid();

	/// <summary>The gun that can be changed now, or null. Classes are for that in a match.</summary>
	Gun OwnGun => !HasKeys && !IsInLobby && !IsMenuOpen && Mount is { IsMounted: true, IsIndexed: true } && Me is { } me && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) && BagOf( me )?.ActiveItem is Gun { GunName: not null } gun ? gun : null;

	static string[] ExtrasFor( Gun gun ) => Kit.ExtrasOf( gun.Parts.Gun );
	static Camo[] CamosFor( Gun gun ) => Camo.For( gun.Parts.Gun ) is { Length: > 1 } camos ? camos : [];
	static string[] VariantsFor( Gun gun ) => GunKind.VariantsOf( gun.PlainName ).Where( x => Mount?.GetGun( x ) is not null ).ToArray();
	static bool HasChoices( Gun gun ) => ExtrasFor( gun ).Length > 1 || CamosFor( gun ).Length > 1 || VariantsFor( gun ).Length > 0;
	/// <summary>Whether there's more than one that could be on it.</summary>
	static bool TakesMany( Gun gun ) => ExtrasFor( gun ).Length > 2;

	/// <summary>All that is on a gun once one more is picked. It takes the place of what doesn't go with it.</summary>
	static string AddExtra( string name, string[] has, string extra )
	{
		var all = has.Where( x => Kit.Fits( x, extra ) ).Append( extra ).ToArray();
		while ( all.Length > 1 && Mount?.GetGun( Kit.FullName( name, Kit.Join( all ) ) ) is null ) all = all[1..];
		return Kit.Join( all );
	}

	static float GunListHigh( int rows ) => rows * KitRowStep + 2 * GunListEdge;
	static float ExtraListHigh( Gun gun ) => GunListHigh( ExtrasFor( gun ).Length + (TakesMany( gun ) ? 1 : 0) );
	static float CamoListTop( Gun gun ) => GunListTop + ExtraListHigh( gun ) + 32;

	/// <summary>First the attachments, then the colours, and the way out.</summary>
	KitButton[] GunButtons( Gun gun )
	{
		var (name, on) = gun.Parts;
		var has = Kit.ExtraList( on );
		bool plain = gun.Variant is null;
		string with( string extra ) => extra == Kit.None ? Kit.None : has.Contains( extra ) && ManyExtras ? Kit.Join( has.Where( x => x != extra ) ) : ManyExtras ? AddExtra( name, has, extra ) : extra;
		static Rect row( float top, int at ) => AtLeft( 4, top + GunListEdge + at * KitRowStep, 216, KitRowHigh );
		float camos = CamoListTop( gun );
		return
		[
			.. ExtrasFor( gun ).Select( ( x, i ) => new KitButton( row( GunListTop, i ), TitleOfExtra( x ), () => gun.Fit( with( x ), gun.Camo ), x, plain ) ),
			.. TakesMany( gun ) ? [new KitButton( row( GunListTop, ExtrasFor( gun ).Length ), $"Several at once: {(ManyExtras ? "on" : "off")}", () => ManyExtras = !ManyExtras, ManyId, plain )] : Array.Empty<KitButton>(),
			.. CamosFor( gun ).Select( ( x, i ) => new KitButton( row( camos, i ), x.Title, () => gun.Fit( on, x.Number ), x.Id, plain ) ),
			.. VariantsFor( gun ).Select( ( x, i ) => new KitButton( AtLeft( 434, GunListTop + GunListEdge + i * KitRowStep, 186, KitRowHigh ), Mount.GetGun( x ).Title, () => gun.Swap( x ), x ) ),
			new( AtLeft( 8, (CamosFor( gun ).Length is > 0 and var rows ? camos + GunListHigh( rows ) : GunListTop + ExtraListHigh( gun )) + 8, 60, 20 ), Words( "MENU_BACK", "Back" ), CloseGuns )
		];
	}

	/// <summary>Goes before everything else that looks at the keys.</summary>
	void ReadGuns()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		var gun = OwnGun;
		bool covered = _overlay.IsOpen || _overlay.IsPauseMenuOpen;
		if ( IsGunMenuOpen && (gun is null || covered) ) CloseGuns();
		if ( gun is null || covered ) return;
		if ( !_hinted && HasChoices( gun ) ) (_hinted, _hintEnds) = (true, GunHintTime);
		if ( Input.Keyboard.Pressed( OpensGuns.ToString() ) )
		{
			if ( IsGunMenuOpen ) CloseGuns();
			else OpenGuns( gun );
		}
		if ( !IsGunMenuOpen ) return;
		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			CloseGuns();
			return;
		}
		MoveInGuns( gun );
		if ( IsGunMenuOpen ) Input.Suppressed = true;
	}

	internal void OpenGuns( Gun gun )
	{
		if ( !HasChoices( gun ) ) return;
		Mount?.Sounds?.PlayFlat( PickSound );
		_gunScreen = MenuScreen.Open( Scene, Click );
		(_gunMouse, _gunAgrees, _hintEnds) = (Mouse.Position, true, 0);
		_gunChoice = Math.Max( 0, Array.FindIndex( GunButtons( gun ), x => x.Id == (gun.Variant ?? gun.Parts.Extra) ) );
	}

	void CloseGuns()
	{
		if ( _gunScreen.IsValid() ) _gunScreen.Destroy();
		_gunScreen = null;
		Input.Suppressed = false;
	}

	void MoveInGuns( Gun gun )
	{
		var buttons = GunButtons( gun );
		int way = (Input.Down( "Backward" ) || Input.Keyboard.Down( "DOWN" ) ? 1 : 0) - (Input.Down( "Forward" ) || Input.Keyboard.Down( "UP" ) ? 1 : 0), step = way == _gunWay ? 0 : way, was = _gunChoice;
		bool agrees = Input.Down( "Jump" ) || Input.Keyboard.Down( "ENTER" ), picks = agrees && !_gunAgrees;
		(_gunWay, _gunAgrees) = (way, agrees);
		_gunChoice = Math.Min( _gunChoice, buttons.Length - 1 );
		if ( step != 0 ) _gunChoice = (_gunChoice + step + buttons.Length) % buttons.Length;
		if ( Mouse.Position != _gunMouse )
		{
			_gunMouse = Mouse.Position;
			if ( Array.FindIndex( buttons, x => x.Place.IsInside( _gunMouse ) ) is >= 0 and var under ) _gunChoice = under;
		}
		if ( _gunChoice != was ) Mount?.Sounds?.PlayFlat( MoveSound );
		if ( picks ) PickGunPart( buttons[_gunChoice] );
	}

	/// <summary>The menu stays, so that one can see what it does and try the next.</summary>
	static void PickGunPart( KitButton button )
	{
		if ( !button.Works ) return;
		Mount?.Sounds?.PlayFlat( PickSound );
		button.Pick();
	}

	void ClickGuns()
	{
		if ( OwnGun is not { } gun ) return;
		var buttons = GunButtons( gun );
		if ( Array.FindIndex( buttons, x => x.Place.IsInside( Mouse.Position ) ) is not (>= 0 and var under) ) return;
		_gunChoice = under;
		PickGunPart( buttons[under] );
	}

	void DrawGuns()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !IsGunMenuOpen && _hintEnds <= 0 || OwnGun is not { } gun || Mount is not { } mount || !Scene.Camera.IsValid() ) return;
		using var hud = Scene.Camera.BeginHud();
		float unit = Unit;
		if ( !IsGunMenuOpen )
		{
			Write( hud, mount, $"Press {OpensGuns} for attachments and camouflage", Screen.Width / 2, 400 * unit, KitSmall * unit, Color.White.WithAlpha( Math.Clamp( _hintEnds, 0, 1 ) ), 0.5f );
			return;
		}
		var (name, on) = gun.Parts;
		var (buttons, extras, camos) = (GunButtons( gun ), ExtrasFor( gun ), CamosFor( gun ));
		Write( hud, mount, TitleOfGun( name ), 10 * unit, 30 * unit, 28 * unit, KitGold, 0 );
		DrawPanel( hud, mount, AtLeft( 0, GunListTop, 224, ExtraListHigh( gun ) ), "Attachment", 224 );
		if ( camos.Length > 0 ) DrawPanel( hud, mount, AtLeft( 0, CamoListTop( gun ), 224, GunListHigh( camos.Length ) ), "Camouflage", 224 );
		if ( VariantsFor( gun ) is { Length: > 0 } variants ) DrawPanel( hud, mount, AtLeft( 430, GunListTop, 194, GunListHigh( variants.Length ) ), "Special versions", 194 );
		var (has, colors) = (Kit.ExtraList( on ), Camo.Get( gun.Camo )?.Id);
		bool isOn( string id ) => gun.Variant is { } variant ? id == variant : id == ManyId ? ManyExtras : id == colors || (has.Length == 0 ? id == Kit.None : has.Contains( id ));
		for ( int i = 0; i < buttons.Length; i++ )
		{
			var button = buttons[i];
			bool isBack = i == buttons.Length - 1;
			DrawKitButton( hud, mount, button, i == _gunChoice, true, isBack );
			// What the gun has now
			if ( !isBack && isOn( button.Id ) ) Shade( hud, new Rect( button.Place.Left, button.Place.Top, 4 * unit, button.Place.Height ), KitGold );
		}
		if ( _gunChoice >= buttons.Length - 1 ) return;
		var pointed = buttons[_gunChoice];
		if ( pointed.Id == ManyId || GunKind.BaseOf( pointed.Id ) is not null ) return;
		bool onExtra = _gunChoice < extras.Length;
		var camo = onExtra ? null : Camo.All.FirstOrDefault( x => x.Id == pointed.Id );
		var (icon, about) = onExtra ? (PictureOfExtra( pointed.Id ), pointed.Id == Kit.None ? "" : CellWords( ExtraRowOf( pointed.Id ), 7 )) : (camo?.Number > 0 ? camo.Icon : null, camo?.About ?? "");
		if ( icon is null && about.Length == 0 ) return;
		float top = onExtra ? GunListTop : CamoListTop( gun );
		Shade( hud, AtLeft( 230, top, 190, 92 ), Color.Black.WithAlpha( 0.6f ) );
		if ( icon is not null ) Picture( hud, icon, AtLeft( 236, top + 6, 40, 40 ), Color.White );
		Write( hud, mount, pointed.Text, (icon is null ? 236 : 282) * unit, (top + 26) * unit, KitSmall * unit, KitGold, 0 );
		Paragraph( hud, mount, about, 236 * unit, (top + 60) * unit, 178 * unit, 15 * unit, KitGrey );
	}
}

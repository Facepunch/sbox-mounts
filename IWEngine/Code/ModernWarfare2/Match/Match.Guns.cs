using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

/// <summary>Letters that Sandbox has no plans for.</summary>
public enum GunMenuKey { K, I, J, L, M, O, P, Y }

// Attachments and camouflage for the gun in one's hands, outside of matches
public sealed partial class Match
{
	[ConVar( "mw2.my_gun_key", ConVarFlags.Saved, Help = "The key that opens the menu with attachments and camouflage for the Modern Warfare 2 gun in your hands." )]
	public static GunMenuKey OpensGuns { get; set; } = GunMenuKey.K;

	[ConVar( "mw2.many_extras", ConVarFlags.Saved, Help = "Put as many attachments on a gun as fit together, outside of matches." )]
	public static bool ManyExtras { get; set; }

	const float GunHintTime = 6;
	/// <param name="Has">It's on the gun now.</param>
	sealed record GunButton( Rect Place, string Text, Action Pick, string Id = null, bool Has = false, bool IsExtra = false, bool Works = true );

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
	static float VariantsTop( Gun gun ) => RowsTop + 40 + (ExtrasFor( gun ).Length + (TakesMany( gun ) ? 1 : 0)) * RowStep;

	/// <summary>First the attachments, then the colours, and the way out. With Bling there can be two, so picking adds one or takes it off.</summary>
	GunButton[] GunButtons( Gun gun )
	{
		var (name, on) = gun.Parts;
		var has = Kit.ExtraList( on );
		var colors = Camo.Get( gun.Camo )?.Id;
		string with( string extra ) => extra == Kit.None ? Kit.None : has.Contains( extra ) ? Kit.Join( has.Where( x => x != extra ) ) : ManyExtras ? AddExtra( name, has, extra ) : has.LastOrDefault( x => Kit.ExtrasWith( name, x ).Contains( extra ) ) is { } other ? Kit.Join( extra, other ) : extra;
		bool plain = gun.Variant is null;
		return
		[
			.. ExtrasFor( gun ).Select( ( x, i ) => new GunButton( AtLeft( 0, RowsTop + 20 + i * RowStep, RowsWide, RowStep ), TitleOfExtra( x ), () => gun.Fit( with( x ), gun.Camo ), x, plain && (x == Kit.None ? has.Length == 0 : has.Contains( x )), true, plain ) ),
			.. TakesMany( gun ) ? [new GunButton( AtLeft( 0, RowsTop + 20 + ExtrasFor( gun ).Length * RowStep, RowsWide, RowStep ), $"SEVERAL AT ONCE: {(ManyExtras ? "ON" : "OFF")}", () => ManyExtras = !ManyExtras, Has: ManyExtras && plain, Works: plain )] : Array.Empty<GunButton>(),
			.. VariantsFor( gun ).Select( ( x, i ) => new GunButton( AtLeft( 0, VariantsTop( gun ) + i * RowStep, RowsWide, RowStep ), Mount.GetGun( x ).Title, () => gun.Swap( x ), Has: gun.Variant == x ) ),
			.. CamosFor( gun ).Select( ( x, i ) => new GunButton( AtLeft( 226, RowsTop + 20 + i * RowStep, 180, RowStep ), x.Title, () => gun.Fit( on, x.Number ), x.Id, plain && x.Id == colors, Works: plain ) ),
			new( BackPlace, Words( "MENU_BACK", "Back" ).ToUpperInvariant(), CloseGuns )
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
		_gunChoice = Math.Max( 0, Array.FindIndex( GunButtons( gun ), x => x.Has ) );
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
	static void PickGunPart( GunButton button )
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
			Write( hud, mount, $"Press {OpensGuns} for attachments and camouflage", Screen.Width / 2, 400 * unit, SmallSize * unit, Color.White.WithAlpha( Math.Clamp( _hintEnds, 0, 1 ) ), 0.5f );
			return;
		}
		var buttons = GunButtons( gun );
		bool hasCamos = CamosFor( gun ).Length > 0;
		Shade( hud, AtLeft( 0, 0, RowsWide, 480 ), Color.Black.WithAlpha( 0.6f ) );
		if ( hasCamos ) Shade( hud, AtLeft( 222, RowsTop, 184, 24 + CamosFor( gun ).Length * RowStep ), Color.Black.WithAlpha( 0.6f ) );
		WriteBig( hud, mount, TitleOfGun( gun.Parts.Gun ), (RowsWide - 4) * unit, 14 * unit, TitleSize * unit, Color.White, 1 );
		WriteBig( hud, mount, Words( "MENU_ATTACHMENTS_CAPS", "ATTACHMENTS" ), (RowsWide - 4) * unit, (RowsTop + 10) * unit, SmallSize * unit, MenuGold, 1 );
		if ( VariantsFor( gun ).Length > 0 ) WriteBig( hud, mount, "SPECIAL VERSIONS", (RowsWide - 4) * unit, (VariantsTop( gun ) - 10) * unit, SmallSize * unit, MenuGold, 1 );
		if ( hasCamos ) WriteBig( hud, mount, Words( "MENU_CAMO_CAPS", "CAMOUFLAGE" ), 230 * unit, (RowsTop + 10) * unit, SmallSize * unit, MenuGold, 0 );
		for ( int i = 0; i < buttons.Length; i++ )
		{
			var button = buttons[i];
			bool pointed = i == _gunChoice, isRight = button.Place.Left > 0;
			if ( pointed ) Picture( hud, isRight ? "popup_button_selection_bar_flipped" : "menu_button_selection_bar", isRight ? button.Place : new Rect( button.Place.Right - 280 * unit, button.Place.Top, 336 * unit, button.Place.Height ), Color.White );
			Write( hud, mount, Fit( mount, button.Text, TextSize * unit, button.Place.Width - 12 * unit ), isRight ? button.Place.Left + 8 * unit : button.Place.Right - 4 * unit, button.Place.Center.y, TextSize * unit, !button.Works ? Color.White.WithAlpha( 0.3f ) : button.Has ? MenuGold : pointed ? Color.White : Color.White.WithAlpha( 0.85f ), isRight ? 0 : 1 );
		}
		if ( buttons.ElementAtOrDefault( _gunChoice ) is not { Id: { } id and not Kit.None } shown ) return;
		var camo = shown.IsExtra ? null : Camo.All.FirstOrDefault( x => x.Id == id );
		var room = AtLeft( hasCamos ? 412 : 270, RowsTop, 200, 110 );
		Shade( hud, room, Color.Black.WithAlpha( 0.6f ) );
		WriteBig( hud, mount, shown.Text, room.Left + 6 * unit, room.Top + 12 * unit, TextSize * unit, Color.White, 0 );
		PictureIn( hud, shown.IsExtra ? PictureOfExtra( id ) : camo?.Number > 0 ? camo.Icon : null, new Rect( room.Left + 6 * unit, room.Top + 24 * unit, 40 * unit, 40 * unit ), Color.White );
		Paragraph( hud, mount, shown.IsExtra ? CellWords( ExtraRowOf( id ), 7 ) : camo?.About, room.Left + 6 * unit, room.Top + 76 * unit, 188 * unit, 14 * unit, Dim );
	}
}

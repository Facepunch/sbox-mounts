namespace BlackOps2;

/// <summary>Keys that nothing else uses, neither Sandbox nor the editor.</summary>
public enum DebugKey { F1, F2, F4, F6, F10 }

// A menu full of cheats and things to test with, for the host
public sealed partial class ZombiesMode
{
	[Flags]
	enum Cheat { None = 0, God = 1, DemiGod = 2, Ammo = 4, OneHit = 8, Unseen = 16, Frozen = 32, Quiet = 64, Info = 128, Labels = 256 }

	[Title( "Debug Menu" ), Group( "Black Ops II" ), Order( 10 )]
	[ConVar( "bo2.debug", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Lets the host open a menu with cheats and things to test with: god mode, unlimited ammo, points, rounds, power-ups and more. Turning it off also turns the cheats off." )]
	public static bool AllowsDebug { get; set; }

	[Title( "Debug Menu Key" ), Group( "Black Ops II" ), Order( 11 )]
	[ConVar( "bo2.debug_key", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "The key that opens and closes the debug menu." )]
	public static DebugKey OpensDebug { get; set; } = DebugKey.F2;

	const float DebugWidth = 218, DebugGap = 14, DebugTop = 92, DebugStep = 25, DebugText = 20, DebugTitle = 44, LabelRange = 2500, FrontDistance = 170, QuickBreak = 2, LiftOff = 4;
	static float[] Speeds => [1, 2, 0.25f, 0.5f];

	/// <param name="Value">What it's set to, for those that stay on.</param>
	/// <param name="Works">Whether it can do something right now.</param>
	sealed record Tool( string Text, Action<PlayerController> Use, Func<string> Value = null, Func<bool> Works = null );
	sealed record ToolGroup( string Title, Tool[] Tools );

	Cheat _cheats;
	float _gameSpeed = 1, _frame;
	bool _debugOpen;
	int? _pointed;
	GameObject _debugScreen;
	ToolGroup[][] _tools;

	bool Uses( Cheat cheat ) => _cheats.HasFlag( cheat ) && AllowsDebug && Networking.IsHost;
	bool IsMine( PlayerController player ) => player.IsValid() && player == Me;

	/// <summary>Whether shots cost this player nothing.</summary>
	internal static bool HasFreeAmmo( PlayerController player ) => Current is { } mode && mode.Uses( Cheat.Ammo ) && mode.IsMine( player );
	/// <summary>Whether zombies act like this one isn't there.</summary>
	internal static bool IsIgnored( GameObject thing ) => Current is { } mode && mode.Uses( Cheat.Unseen ) && mode.IsMine( PlayerFrom( thing ) );
	internal static bool AreFrozen => Current is { } mode && mode.Uses( Cheat.Frozen );
	internal static bool KillsAtOnce => Current is { } mode && mode.Uses( Cheat.OneHit );

	Tool Switch( string text, Cheat cheat, Cheat instead = Cheat.None ) =>
		new( text, _ => _cheats = (_cheats ^ cheat) & ~instead, () => _cheats.HasFlag( cheat ) ? "On" : "Off" );

	/// <summary>All of it, column by column.</summary>
	ToolGroup[][] Tools => _tools ??=
	[
		[
			new( "CHEATS",
			[
				Switch( "God Mode", Cheat.God, Cheat.DemiGod ),
				Switch( "Demi-God Mode", Cheat.DemiGod, Cheat.God ),
				Switch( "Unlimited Ammo", Cheat.Ammo ),
				Switch( "One-Hit Kills", Cheat.OneHit ),
				Switch( "Zombies Ignore Me", Cheat.Unseen ),
				new( "Fly", ToggleFlight, () => FlightOf( Me ) is { Enabled: true } ? "On" : "Off" )
			] ),
			new( "POINTS",
			[
				new( "+1,000", me => AddPoints( me, 1000 ), Works: () => IsPlaying ),
				new( "+10,000", me => AddPoints( me, 10000 ), Works: () => IsPlaying ),
				new( "+100,000", me => AddPoints( me, 100000 ), Works: () => IsPlaying ),
				new( "Back to 0", me => Points[IdOf( me )] = 0, Works: () => IsPlaying )
			] )
		],
		[
			new( "PLAYER",
			[
				new( "Full Health", me => { if ( PlayerHealth.Of( me ) is { } health ) health.SetNow( health.Most ); } ),
				new( "Full Ammo", me => { foreach ( var gun in GunsOf( me ) ) Refill( me, gun ); if ( HasLoose( me ) || Restricts ) RefillGrenades( me ); } ),
				new( "All Perks", GiveAllPerks ),
				new( "No Perks", me => { StopDrinking( IdOf( me ), HealthOf( me ) ); Lose( me ); } ),
				new( "Upgrade This Gun", me => Upgrade( me ), Works: () => Me is { } me && !IsDown( me ) && BagOf( me )?.ActiveItem is Gun gun && UpgradeOf( gun ) is not null ),
				new( "Go Down", Fall, Works: () => IsPlaying && Restricts && Me is { } me && !IsDown( me ) ),
				new( "Get Up", me => GetUp( me, me ), Works: () => IsPlaying && Me is { } me && IsDown( me ) && !IsOut( me ) )
			] ),
			new( "GRENADES AND KNIVES",
			[
				new( "Frag Grenades", me => GiveAll( me, Throwable.Frag ) ),
				new( "Semtex", me => GiveAll( me, Throwable.Semtex ) ),
				new( "Monkey Bombs", me => GiveAll( me, Throwable.Monkey ) ),
				new( "Claymores", me => GiveAll( me, Throwable.Claymore ) ),
				new( "Bowie Knife", me => TakeBlade( me, Blade.Bowie ), Works: CanTakeBlade ),
				new( "Galvaknuckles", me => TakeBlade( me, Blade.Knuckles ), Works: CanTakeBlade )
			] )
		],
		[
			new( "ROUNDS",
			[
				new( "Zombies Mode", _ => Enabled = !Enabled, () => Enabled ? "On" : "Off" ),
				new( "Next Round", _ => GoTo( Round + 1 ), Works: () => IsPlaying ),
				new( "5 Rounds Ahead", _ => GoTo( Round + 5 ), Works: () => IsPlaying ),
				new( "Round Before", _ => GoTo( Round - 1 ), Works: () => IsPlaying && Round > 1 ),
				new( "End This Round", _ => { _left = 0; KillAll(); }, Works: () => Phase == RoundPhase.Fight ),
				new( "Start Over", _ => StartOver(), Works: () => Phase != RoundPhase.Off )
			] ),
			new( "POWER-UPS",
			[
				PowerTool( "Max Ammo", PowerUpKind.MaxAmmo ),
				PowerTool( "Insta-Kill", PowerUpKind.InstaKill ),
				PowerTool( "Double Points", PowerUpKind.DoublePoints ),
				PowerTool( "Nuke", PowerUpKind.Nuke ),
				PowerTool( "Carpenter", PowerUpKind.Carpenter )
			] )
		],
		[
			new( "ZOMBIES",
			[
				new( "Spawn One", me => SpawnBy( me, 1 ) ),
				new( "Spawn Ten", me => SpawnBy( me, 10 ) ),
				new( "Kill All", _ => KillAll() ),
				Switch( "Freeze", Cheat.Frozen ),
				Switch( "Stop New Ones", Cheat.Quiet )
			] ),
			new( "TESTING",
			[
				Switch( "Show Numbers", Cheat.Info ),
				Switch( "Show Zombie Health", Cheat.Labels ),
				new( "Game Speed", _ => SetSpeed( Speeds[(Array.IndexOf( Speeds, _gameSpeed ) + 1) % Speeds.Length] ), () => $"{_gameSpeed:0.##}x" ),
				new( "Turn On The Power", _ => PowerAll(), Works: () => Map?.Layout is { Switches.Length: > 0 } layout && layout.Switches.Any( x => !IsOn( x.Id ) ) ),
				new( "Build Everything", _ => BuildAll(), Works: () => Phase != RoundPhase.Off && Builds.Any( x => !IsBuilt( x ) ) ),
				new( "Shock Every Box", _ => ShockAll(), Works: () => Map?.Layout.Shocks.Any( x => !IsShocked( x ) ) == true ),
				new( "Go To The Bridge", GoToBridge, Works: () => IsPlaying && HasBridge ),
				new( "Break All Boards", _ => TearAll(), Works: () => Map?.Layout is { Windows.Length: > 0 } ),
				new( "Place Machines Here", _ => MoveMachines(), Works: () => Phase != RoundPhase.Off ),
				new( "All Cheats Off", _ => ForgetCheats() )
			] )
		]
	];

	Tool PowerTool( string text, PowerUpKind kind ) => new( text, _ => Take( kind ), Works: () => Phase == RoundPhase.Fight || kind != PowerUpKind.InstaKill && IsPlaying );

	void AddPoints( PlayerController me, int amount ) => Points[IdOf( me )] = Points.GetValueOrDefault( IdOf( me ) ) + amount;

	void GiveAllPerks( PlayerController me )
	{
		if ( IsDown( me ) ) return;
		StopDrinking( IdOf( me ), HealthOf( me ) );
		HealthOf( me ).Body = me.GameObject;
		foreach ( var perk in Perks.All ) if ( !Has( me, perk ) ) GivePerk( me, perk );
	}

	bool CanTakeBlade() => Me is { } me && !IsDown( me ) && !IsBusy( me );
	void TakeBlade( PlayerController me, Blade blade )
	{
		HealthOf( me ).Body = me.GameObject;
		SellBlade( me, blade );
	}

	/// <summary>Straight to the start of another round.</summary>
	void GoTo( int round )
	{
		ClearHorde();
		BringBack();
		_left = 0;
		Round = Math.Max( 1, round );
		Phase = RoundPhase.Break;
		_wait = QuickBreak;
	}

	void KillAll()
	{
		foreach ( var zombie in Scene.GetAllComponents<Zombie>().Where( x => !x.IsDying ).ToArray() ) zombie.Perish();
	}

	/// <summary>Zombies in front of someone. During a round they are part of it.</summary>
	async void SpawnBy( PlayerController me, int count )
	{
		var kinds = Kinds;
		try
		{
			foreach ( var kind in kinds ) await Zombie.Prepare( kind );
		}
		catch ( Exception e )
		{
			Mount?.LogWarning( $"Couldn't get the zombies ready: {e.Message}" );
			return;
		}
		for ( int i = 0; i < count && me.IsValid(); i++ )
		{
			if ( GameObject.GetPrefab( Zombie.PrefabOf( Game.Random.FromArray( kinds ) ) ) is not { IsValid: true } prefab ) return;
			var way = Rotation.FromYaw( me.EyeTransform.Rotation.Yaw() + (count == 1 ? 0 : Game.Random.Float( -50, 50 )) ).Forward;
			var from = me.WorldPosition + Vector3.Up * 40;
			var ahead = Scene.Trace.Ray( from, from + way * (FrontDistance + (count == 1 ? 0 : Game.Random.Float( 250 ))) ).Radius( 16 ).IgnoreGameObjectHierarchy( me.GameObject ).WithoutTags( "trigger", "playerclip" ).Run().EndPosition;
			var ground = Scene.Trace.Ray( ahead, ahead + Vector3.Down * 300 ).IgnoreDynamic().IgnoreGameObjectHierarchy( me.GameObject ).WithoutTags( "trigger", "playerclip" ).Run();
			var body = prefab.Clone( new Transform( ground.Hit ? ground.EndPosition : me.WorldPosition, Rotation.LookAt( -way ) ) );
			if ( body.GetComponent<Zombie>() is not { } zombie )
			{
				body.Destroy();
				return;
			}
			body.Flags |= GameObjectFlags.NotSaved;
			if ( IsPlaying )
			{
				zombie.Join( Round, RoundRules.Pace( Round ) );
				_horde.Add( new Hunter { Zombie = zombie } );
			}
			body.NetworkSpawn();
			await GameTask.Yield();
		}
	}

	void MoveMachines()
	{
		foreach ( var machine in _machines.Where( x => x.IsValid() ) ) machine.Destroy();
		_machines.Clear();
		PlaceMachines();
	}

	/// <summary>Sandbox's own way to fly. The key for it is the knife during the rounds.</summary>
	static Sandbox.Movement.MoveMode FlightOf( PlayerController player ) =>
		player.IsValid() ? player.GetComponents<Sandbox.Movement.MoveMode>( true ).FirstOrDefault( x => x.GetType().Name == "NoclipMoveMode" ) : null;

	static void ToggleFlight( PlayerController me )
	{
		if ( FlightOf( me ) is not { } flight || IsDown( me ) ) return;
		flight.Enabled = !flight.Enabled;
		if ( flight.Enabled ) me.WorldPosition += Vector3.Up * LiftOff;
	}

	void SetSpeed( float speed )
	{
		_gameSpeed = speed;
		Scene.TimeScale = speed;
	}

	void ForgetCheats()
	{
		_cheats = Cheat.None;
		if ( _gameSpeed != 1 ) SetSpeed( 1 );
		if ( FlightOf( Me ) is { Enabled: true } flight ) flight.Enabled = false;
	}

	/// <summary>Goes before the other menu.</summary>
	void ReadDebug()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( !AllowsDebug || !Networking.IsHost )
		{
			if ( _debugOpen ) CloseDebug();
			if ( _cheats != Cheat.None || _gameSpeed != 1 ) ForgetCheats();
			return;
		}
		if ( _overlay.IsOpen || _overlay.IsPauseMenuOpen ) return;
		if ( Input.Keyboard.Pressed( OpensDebug.ToString() ) )
		{
			if ( _debugOpen ) CloseDebug();
			else OpenDebug();
		}
		if ( !_debugOpen ) return;
		if ( Input.EscapePressed )
		{
			Input.EscapePressed = false;
			CloseDebug();
			return;
		}
		var before = _pointed;
		_pointed = ToolAt( Mouse.Position )?.Index;
		if ( _pointed is not null && _pointed != before ) Mount?.Sounds?.PlayFlat( "cac_main_nav" );
	}

	void OpenDebug()
	{
		if ( IsMenuOpen ) CloseMenu();
		_debugOpen = true;
		_pointed = null;
		if ( !_debugScreen.IsValid() ) _debugScreen = MenuScreen.Open( Scene );
		Mount?.Sounds?.PlayFlat( "uin_main_pause" );
	}

	void CloseDebug()
	{
		_debugOpen = false;
		if ( _debugScreen.IsValid() ) _debugScreen.Destroy();
		_debugScreen = null;
		Input.Suppressed = false;
	}

	void ClickDebug( Vector2 mouse )
	{
		if ( ToolAt( mouse ) is not { } hit || hit.Tool.Works?.Invoke() == false || Me is not { } me || !Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) ) return;
		Mount?.Sounds?.PlayFlat( "uin_main_nav" );
		hit.Tool.Use( me );
	}

	/// <summary>What the cheats do all the time, on the host.</summary>
	void TendCheats()
	{
		if ( !Uses( Cheat.Ammo ) || Me is not { } me || BagOf( me )?.ActiveItem is not BaseCombatWeapon held ) return;
		if ( held.UsesPrimaryClip && held.Clip1 < held.ClipMaxSize ) held.Clip1 = held.ClipMaxSize;
		if ( held.PrimaryAmmoType is { } ammo && BagOf( me ).GetAmmo( ammo ) < ammo.MaxReserve ) BagOf( me ).SetAmmo( ammo, ammo.MaxReserve );
	}

	/// <summary>Smaller on screens that aren't wide enough for all columns.</summary>
	static float DebugUnit => MathF.Min( Screen.Height / ScreenHeight, Screen.Width / (4 * (DebugWidth + DebugGap) + DebugGap * 3) );

	/// <summary>Where everything is, with a title above each group.</summary>
	IEnumerable<(int Index, Tool Tool, string Title, Rect Place)> Layout()
	{
		float unit = DebugUnit, left = (Screen.Width - (Tools.Length * (DebugWidth + DebugGap) - DebugGap) * unit) / 2;
		int index = 0;
		foreach ( var column in Tools )
		{
			float y = DebugTop * unit;
			foreach ( var group in column )
			{
				yield return (-1, null, group.Title, new Rect( left, y, DebugWidth * unit, DebugStep * unit ));
				y += (DebugStep + 6) * unit;
				foreach ( var tool in group.Tools )
				{
					yield return (index++, tool, null, new Rect( left, y, DebugWidth * unit, DebugStep * unit ));
					y += DebugStep * unit;
				}
				y += 18 * unit;
			}
			left += (DebugWidth + DebugGap) * unit;
		}
	}

	(int Index, Tool Tool)? ToolAt( Vector2 mouse )
	{
		foreach ( var (index, tool, _, place) in Layout() ) if ( tool is not null && place.IsInside( mouse ) ) return (index, tool);
		return null;
	}

	void DrawDebug()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !AllowsDebug || !Networking.IsHost || Mount is not { IsMounted: true } mount || !Scene.Camera.IsValid() ) return;
		_frame = MathX.Lerp( _frame, RealTime.Delta, 0.05f );
		if ( !_debugOpen && _cheats == Cheat.None && _gameSpeed == 1 || IsMenuOpen ) return;
		using var hud = Scene.Camera.BeginHud();
		float unit = DebugUnit;
		if ( _debugOpen )
		{
			DrawTools( hud, mount, unit );
			return;
		}
		if ( Uses( Cheat.Labels ) ) DrawLabels( hud, mount, unit );
		float x = 14 * unit, y = 60 * unit;
		// So that nobody forgets
		var active = Tools.SelectMany( c => c ).SelectMany( g => g.Tools ).Where( t => t.Text is not ("Show Numbers" or "Show Zombie Health" or "Zombies Mode" or "Game Speed") && t.Value?.Invoke() == "On" ).Select( t => t.Text ).ToList();
		if ( _gameSpeed != 1 ) active.Add( $"{_gameSpeed:0.##}x Speed" );
		if ( active.Count > 0 ) Write( hud, mount, string.Join( "  -  ", active ), x, y, 17 * unit, KeyColor.WithAlpha( 0.8f ), 0 );
		if ( !Uses( Cheat.Info ) ) return;
		foreach ( var line in Numbers() )
		{
			y += 19 * unit;
			Write( hud, mount, line, x, y, 17 * unit, Color.White, 0 );
		}
	}

	IEnumerable<string> Numbers()
	{
		yield return $"{(_frame > 0 ? 1 / _frame : 0):0} FPS, {_frame * 1000:0.0} ms";
		if ( Phase == RoundPhase.Off ) yield return "Zombies Mode is off";
		else yield return $"Round {Round}, {Phase switch { RoundPhase.Break => $"starts in {Math.Max( 0, _wait ):0} s", RoundPhase.Fight => $"{_left} still to come", _ => "over" }}";
		yield return $"{Scene.GetAllComponents<Zombie>().Count( z => !z.IsDying )} zombies alive, {RoundRules.Health( CurrentRound ):0} health each";
		if ( Me is not { } me ) yield break;
		if ( PlayerHealth.Of( me ) is { } health ) yield return $"Health {health.Now:0} of {health.Most:0}";
		yield return $"Speed {me.Velocity.WithZ( 0 ).Length:0}, at {me.WorldPosition.x:0} {me.WorldPosition.y:0} {me.WorldPosition.z:0}";
		if ( BagOf( me )?.ActiveItem is Gun { Kind: { } kind } gun ) yield return $"{gun.GunName}, damage {kind.Weapon.Damage:0}, {gun.Clip1} loaded, {SpareAmmo( me, gun )} spare";
	}

	void DrawLabels( Painter hud, GameMount mount, float unit )
	{
		var camera = Scene.Camera;
		foreach ( var zombie in Scene.GetAllComponents<Zombie>() )
		{
			if ( zombie.IsDying ) continue;
			var over = zombie.WorldPosition + Vector3.Up * 82;
			if ( over.Distance( camera.WorldPosition ) > LabelRange || Vector3.Dot( over - camera.WorldPosition, camera.WorldRotation.Forward ) <= 0 ) continue;
			var at = camera.PointToScreenPixels( over );
			Write( hud, mount, $"{zombie.Health:0} / {zombie.MaxHealth:0}", at.x, at.y, 17 * unit, Color.Lerp( new Color( 1, 0.25f, 0.2f ), Color.White, zombie.MaxHealth > 0 ? zombie.Health / zombie.MaxHealth : 1 ), 0.5f );
		}
	}

	void DrawTools( Painter hud, GameMount mount, float unit )
	{
		Shade( hud, new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( 0.72f ) );
		var all = Layout().ToArray();
		float left = all[0].Place.Left;
		Write( hud, mount, "DEBUG MENU", left, 48 * unit, DebugTitle * unit, Color.White, 0 );
		Write( hud, mount, $"{OpensDebug} or Escape closes this. The game goes on.", left + Measure( mount, "DEBUG MENU", DebugTitle * unit ) + 18 * unit, 55 * unit, 18 * unit, Pale.WithAlpha( 0.8f ), 0 );
		foreach ( var (index, tool, title, place) in all )
		{
			if ( tool is null )
			{
				Write( hud, mount, title, place.Left, place.Center.y, 22 * unit, Orange, 0 );
				Shade( hud, new Rect( place.Left, place.Bottom, place.Width, MathF.Max( 1, unit ) ), Orange.WithAlpha( 0.6f ) );
				continue;
			}
			bool works = tool.Works?.Invoke() != false, pointed = index == _pointed && works;
			if ( pointed ) Shade( hud, place, Orange.WithAlpha( 0.3f ) );
			var color = works ? Color.White : Color.White.WithAlpha( 0.3f );
			Write( hud, mount, tool.Text, place.Left + 6 * unit, place.Center.y, DebugText * unit, color, 0 );
			if ( tool.Value?.Invoke() is { } value ) Write( hud, mount, value, place.Right - 6 * unit, place.Center.y, DebugText * unit, value is "Off" or "1x" ? Pale.WithAlpha( 0.6f ) : KeyColor, 1 );
		}
		Write( hud, mount, "Points, rounds and power-ups need Zombies Mode to be on.", left, Screen.Height - 28 * unit, 17 * unit, Pale.WithAlpha( 0.7f ), 0 );
	}
}

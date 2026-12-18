using System;
using Sandbox.Npcs;

namespace Source1.Tf2;

/// <summary>
/// The Spy's Invis Watch and disguises, kept on each player's <see cref="Tf2SpyState"/> by the host. The secondary attack
/// cloaks and uncloaks: a full meter lasts 10 seconds and refills in 30. Fading out takes a second and back in two. A
/// cloaked Spy can't attack. Disguising takes 2 seconds; attacking drops the disguise. Values are the TF2 wiki's where it
/// gives them; the fade times are tuned by eye.
/// </summary>
public sealed class Tf2Spy : GameObjectSystem<Tf2Spy>, ITf2WeaponEvents
{
	public const float CloakDrain = 10, CloakRegen = 3.3f, FadeOut = 1, FadeIn = 2, DisguiseTime = 2;

	readonly Dictionary<Tf2SpyState, (string Class, bool Blue, RealTimeUntil Done)> _disguising = new();

	public Tf2Spy( Scene scene ) : base( scene )
	{
		Listen( Stage.StartUpdate, 5, ReadInput, "Tf2SpyInput" );
		Listen( Stage.FinishFixedUpdate, 0, Tick, "Tf2Spy" );
		Listen( Stage.FinishUpdate, 24, DrawMeter, "Tf2SpyMeter" );
	}

	static bool IsSpy( PlayerController player ) => Tf2SpyState.IsSpy( player );

	void ReadInput()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor ) return;
		var player = Tf2Teams.Local( Scene );
		if ( !IsSpy( player ) || Tf2Teams.Rules.MenuOpen || !HoldsSpyTool( player ) ) return;
		// The Disguise Kit's menu uses the secondary attack to close.
		if ( player.GameObject.GetComponent<BaseInventoryComponent>()?.ActiveItem is Tf2DisguiseKit { MenuOpen: true } ) return;
		if ( Input.Pressed( "attack2" ) ) ToggleCloak();
	}

	/// <summary>
	/// Whether the secondary attack is the cloak: always for a Spy, and without classes only while a Spy weapon is out, so
	/// other weapons keep their own secondary attack.
	/// </summary>
	static bool HoldsSpyTool( PlayerController player )
	{
		if ( Tf2Teams.ClassOf( player ) == "spy" ) return true;
		var held = player.GameObject.GetComponent<BaseInventoryComponent>()?.ActiveItem;
		return held is Tf2DisguiseKit or Tf2SapperWeapon or Tf2Knife
			|| held?.GameObject.PrefabInstanceSource is { } prefab && (prefab.Contains( "/weapons/revolver" ) || prefab.Contains( "/weapons/ambassador" ));
	}

	static PlayerController Caller( Scene scene ) => scene.GetAllComponents<PlayerController>().FirstOrDefault( x =>
		Rpc.Caller is null || Rpc.Caller == Connection.Local ? !x.IsProxy : x.Network.Owner == Rpc.Caller );

	[Rpc.Host]
	static void ToggleCloak()
	{
		var player = Caller( Game.ActiveScene );
		if ( !IsSpy( player ) || Tf2Teams.Of( player, create: true ) is not { } team ) return;
		if ( team.Cloaked )
		{
			team.Cloaked = false;
			PlayerSound( player.GameObject, "Player.Spy_UnCloak" );
		}
		else if ( team.Invisibility <= 0 && team.CloakMeter >= 10 )
		{
			team.Cloaked = true;
			// Cloaking drops the disguise's smoke but keeps the disguise.
			PlayerSound( player.GameObject, "Player.Spy_Cloak" );
		}
	}

	/// <summary>Starts a disguise as <paramref name="cls"/> on the given team. Empty removes it.</summary>
	[Rpc.Host]
	public static void Disguise( string cls, bool blue )
	{
		var player = Caller( Game.ActiveScene );
		if ( !IsSpy( player ) || Tf2Teams.Of( player, create: true ) is not { } team || Current is not { } system ) return;
		if ( string.IsNullOrEmpty( cls ) )
		{
			Undisguise( player );
			return;
		}
		system._disguising[team] = (cls, blue, DisguiseTime);
		PlayerSound( player.GameObject, "Player.Spy_Disguise" );
		DisguiseSmoke( player.GameObject, Tf2Teams.IsBlue( player ) );
	}

	/// <summary>Drops the disguise, as attacking does. Host only.</summary>
	public static void Undisguise( PlayerController player )
	{
		if ( !Networking.IsHost || Tf2Teams.Of( player ) is not { } team ) return;
		Current?._disguising.Remove( team );
		if ( string.IsNullOrEmpty( team.DisguiseClass ) ) return;
		team.DisguiseClass = "";
		DisguiseSmoke( player.GameObject, Tf2Teams.IsBlue( player ) );
	}

	/// <summary>Called when a Spy attacks: drops the disguise. Safe to call for anyone.</summary>
	public static void Attacked( GameObject attacker )
	{
		var player = attacker?.GetComponentInParent<PlayerController>();
		if ( !IsSpy( player ) || Tf2Teams.Of( player ) is not { DisguiseClass.Length: > 0 } ) return;
		if ( Networking.IsHost ) Undisguise( player );
		else if ( !player.IsProxy ) DropDisguise();
	}

	[Rpc.Host]
	static void DropDisguise()
	{
		if ( Caller( Game.ActiveScene ) is { } player && IsSpy( player ) ) Undisguise( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayerSound( GameObject player, string name )
	{
		if ( !Application.IsDedicatedServer && player.IsValid() && Sounds.Sound( name, "tf2" ) is { } sound ) Sound.Play( sound, player.WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void DisguiseSmoke( GameObject player, bool blue )
	{
		if ( Application.IsDedicatedServer || !player.IsValid() ) return;
		var effect = MountedEffects.Spawn( blue ? "spy_start_disguise_blue" : "spy_start_disguise_red", new Transform( player.WorldPosition ), "tf2" );
		if ( effect.IsValid() ) effect.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 3;
	}

	void Tick()
	{
		if ( !Networking.IsHost || Scene.IsEditor ) return;
		var dt = Time.Delta;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( Tf2Teams.Of( player ) is not { } team ) continue;
			if ( !IsSpy( player ) || Npcs.HealthOf( player.GameObject ) is not { Health: > 0 } )
			{
				if ( team.Cloaked ) team.Cloaked = false;
				if ( team.Invisibility != 0 ) team.Invisibility = 0;
				if ( !string.IsNullOrEmpty( team.DisguiseClass ) && !IsSpy( player ) ) team.DisguiseClass = "";
				if ( !IsSpy( player ) && team.CloakMeter != 100 ) team.CloakMeter = 100;
				continue;
			}
			if ( team.Cloaked )
			{
				team.CloakMeter = MathF.Max( 0, team.CloakMeter - CloakDrain * dt );
				if ( team.CloakMeter <= 0 )
				{
					team.Cloaked = false;
					PlayerSound( player.GameObject, "Player.Spy_UnCloak" );
				}
			}
			else team.CloakMeter = MathF.Min( 100, team.CloakMeter + CloakRegen * dt );
			var target = team.Cloaked ? 1 : 0;
			var step = dt / (team.Cloaked ? FadeOut : FadeIn);
			var next = target > team.Invisibility ? MathF.Min( 1, team.Invisibility + step ) : MathF.Max( 0, team.Invisibility - step );
			if ( next != team.Invisibility ) team.Invisibility = next;
		}
		foreach ( var (team, pending) in _disguising.ToList() )
		{
			if ( !team.IsValid() )
			{
				_disguising.Remove( team );
				continue;
			}
			if ( pending.Done > 0 ) continue;
			_disguising.Remove( team );
			team.DisguiseClass = pending.Class;
			team.DisguiseBlue = pending.Blue;
		}
	}

	void ITf2WeaponEvents.OnAttacked( GameObject attacker ) => Attacked( attacker );

	/// <summary>The local Spy's cloak meter, bottom right, while a Spy's weapon is out.</summary>
	void DrawMeter()
	{
		if ( Application.IsDedicatedServer || Scene.IsEditor || Scene.Camera is not { } camera ) return;
		if ( Tf2Teams.Local( Scene ) is not { } player || player.ThirdPerson || !IsSpy( player ) || !HoldsSpyTool( player ) ) return;
		if ( Tf2Teams.Of( player ) is not { } team ) return;
		using var painter = camera.BeginOverlay();
		var screen = camera.ScreenRect.Size;
		var label = team.DisguiseClass is { Length: > 0 } disguise ? $"{Tf2ClassNames.Find( disguise )?.Title ?? disguise}" : "CLOAK";
		Tf2Hud.CounterPanel( painter, screen, Tf2Teams.IsBlue( player ), null, label, row: 0, fill: team.CloakMeter / 100 );
	}
}

/// <summary>
/// The Spy's Disguise Kit, from tf_weapon_pda_spy. Taking it out opens TF2's disguise menu: 1 to 9 pick a class
/// (Scout, Soldier, Pyro, Demoman, Heavy, Engineer, Medic, Sniper, Spy), minus switches between the enemy's team and
/// your own, 0 removes the disguise. The kit then goes away again.
/// </summary>
[Title( "Disguise Kit" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2DisguiseKit : Weapon
{
	static readonly string[] Classes = ["scout", "soldier", "pyro", "demo", "heavy", "engineer", "medic", "sniper", "spy"];
	static readonly string[] Keys = ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9"];

	bool _ownTeam;
	IDisposable _menuInput;
	public bool MenuOpen => IsActive && HasOwner && !Owner.IsProxy;

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2DisguiseKit>( 3, "pda_spy", "Disguise Kit", "models/weapons/w_models/w_cigarette_case.mdl",
			"models/weapons/v_models/v_pda_spy.mdl", w =>
			{
				w.DisplayName = "Disguise Kit";
				w.HoldType = "slam";
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 70; } );

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) { }

	protected override void OnEnabled()
	{
		base.OnEnabled();
		_menuInput = Scene.AddHook( GameObjectSystem.Stage.StartUpdate, 0, ReadKeys, nameof( Tf2DisguiseKit ), "Pick a disguise with the number keys" );
	}

	protected override void OnDisabled()
	{
		_menuInput?.Dispose();
		_menuInput = null;
		base.OnDisabled();
	}

	void ReadKeys()
	{
		if ( !MenuOpen || IsDeploying ) return;
		if ( Input.Keyboard.Pressed( "-" ) || Input.Keyboard.Pressed( "minus" ) ) _ownTeam = !_ownTeam;
		if ( Input.Pressed( "attack2" ) || Input.Pressed( "Slot0" ) || Input.Keyboard.Pressed( "0" ) )
		{
			Input.ReleaseAction( "attack2" );
			if ( Input.Keyboard.Pressed( "0" ) || Input.Pressed( "Slot0" ) ) Tf2Spy.Disguise( "", false );
			PutAway();
			return;
		}
		for ( var i = 0; i < Keys.Length; i++ )
		{
			if ( !Input.Pressed( Keys[i] ) ) continue;
			Input.ReleaseAction( Keys[i] );
			var blue = Tf2Teams.IsBlue( Owner );
			Tf2Spy.Disguise( Classes[i], _ownTeam ? blue : !blue );
			PutAway();
			return;
		}
	}

	/// <summary>TF2 goes back to the last weapon once a disguise is picked.</summary>
	void PutAway()
	{
		var inventory = Owner?.GameObject.GetComponent<BaseInventoryComponent>();
		var back = inventory?.Items.FirstOrDefault( x => x != this && x is BaseCombatWeapon && x.GameObject.PrefabInstanceSource?.Contains( "/tf2/" ) == true );
		if ( back.IsValid() ) inventory.Switch( back, true );
	}

	public override void DrawHud( Painter painter, Vector2 crosshair )
	{
		base.DrawHud( painter, crosshair );
		if ( !MenuOpen ) return;
		var screen = crosshair * 2;
		var view = Tf2Hud.Layout.Centered( screen, -225, -80 );
		Tf2Hud.MenuBackground( painter, view, 0, 0, 450, 170 );
		var enemyBlue = !Tf2Teams.IsBlue( Owner );
		var showBlue = _ownTeam ? !enemyBlue : enemyBlue;
		Tf2Hud.Label( painter, $"DISGUISE AS {(showBlue ? "BLU" : "RED")}", view.Area( 20, 10, 410, 24 ), view.Units( 14 ), Tf2Hud.TanLight, TextFlag.Left );
		Tf2Hud.Label( painter, "[-] switch team   [0] remove   [right-click] cancel", view.Area( 20, 140, 410, 20 ), view.Units( 9 ), Tf2Hud.TanLight, TextFlag.Left, 400 );
		for ( var i = 0; i < Classes.Length; i++ )
		{
			var info = Tf2ClassNames.Find( Classes[i] );
			var x = 20 + (i % 5) * 84;
			var y = 40 + (i / 5) * 48;
			var area = view.Area( x, y, 78, 42 );
			Tf2Hud.Fill( painter, area, showBlue ? new Color( 0.3f, 0.38f, 0.5f, 0.9f ) : new Color( 0.62f, 0.19f, 0.18f, 0.9f ) );
			Tf2Hud.Label( painter, $"{i + 1}", view.Area( x + 4, y + 2, 20, 14 ), view.Units( 10 ), Tf2Hud.TanLight, TextFlag.Left );
			Tf2Hud.Label( painter, info?.Title ?? Classes[i], view.Area( x, y + 14, 78, 24 ), view.Units( 10 ), Color.White, TextFlag.Center );
		}
	}
}

/// <summary>
/// The Spy's Sapper, from tf_weapon_builder (obj_attachment_sapper). Aimed at an enemy building within reach, the primary
/// attack plants one: the building stops working and loses 25 health a second until the sapper or the building is gone.
/// A sapper has 100 health, so an Engineer's wrench knocks it off in two hits.
/// </summary>
[Title( "Sapper" )]
[Category( "Team Fortress 2" )]
public sealed class Tf2SapperWeapon : Weapon
{
	const float Reach = 150;
	/// <summary>TF2 slot name, for the loadout panel.</summary>
	public const string SlotName = "building";

	[Entities.Definitions]
	public static IEnumerable<EntityDefinition> Definitions() =>
		TeamWeapons.Pair<Tf2SapperWeapon>( 1, "sapper", "Sapper", "models/weapons/w_models/w_sapper.mdl",
			"models/weapons/v_models/v_sapper_spy.mdl", w =>
			{
				w.DisplayName = "Sapper";
				w.HoldType = "slam";
				w.UsesAmmo = false;
				w.UsableByNpcs = false;
				w.PrimaryDelay = 0.5f;
			}, v => { v.ReplaceHands = false; v.FieldOfView = 54; } );

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack() && !Tf2SpyState.BlocksAttack( Owner );
	public override bool CanSecondaryAttack() => false;
	public override void DrawCrosshair( Painter painter, Vector2 center ) => Tf2Hud.Crosshair( this, painter, center, Scene.Camera.ScreenRect.Height );

	public override void PrimaryAttack()
	{
		SetNextPrimaryFire( PrimaryDelay );
		Plant();
	}

	[Rpc.Host]
	void Plant()
	{
		if ( !HasOwner ) return;
		var eye = Owner.EyeTransform;
		var tr = Scene.Trace.Ray( eye.Position, eye.Position + eye.Rotation.Forward * Reach ).Radius( 4 )
			.IgnoreGameObjectHierarchy( Owner.GameObject ).WithoutTags( "trigger", "projectile", "player" ).Run();
		if ( Tf2Sapper.BuildingOf( tr.GameObject ) is not { } building ) return;
		if ( building.Blue == Tf2Teams.IsBlue( Owner ) || Tf2Sapper.On( (building as Component).GameObject ).IsValid() ) return;
		Tf2Spy.Undisguise( Owner );
		Tf2Sapper.Attach( building, Owner.GameObject, this );
	}
}

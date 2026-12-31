using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>What players hold that isn't a gun. Fire is what a broken Molotov leaves behind.</summary>
enum Gear { None, Frag, Stick, Molotov, Fire, Monkey, Betty, Knife, Bowie, Drink }

// Knives, grenades and mines, which are weapons like any other for the game
sealed partial class GunKind
{
	public const string KnifeId = "knife", BowieId = "bowie_knife", FireId = "napalmblob";
	const string InHandSuffix = "_in_hand", Flourish = "viewmodel_zombie_bowie";
	const string KnifeModel = "viewmodel_usa_kbar_knife", KnifeWorld = "weapon_usa_kbar_knife", BowieModel = "viewmodel_knife_bowie";
	/// <summary>What the knife of all the guns does, and what a map's script sets for the Bowie knife.</summary>
	const int KnifeDamage = 150, BowieDamage = 1000;
	const float KnifeRaise = 0.35f;
	/// <summary>Where the animation that shows off the Bowie knife has it up in front, after it came into view.</summary>
	const float InHand = 0.2f;

	/// <param name="Ready">How far the hands have come up in the animation that pulls the pin, from where they are out of sight.</param>
	/// <param name="Lift">How much higher than in the game it's held, for what would hardly be in view.</param>
	/// <param name="Sounds">What the game plays by itself while the pin is pulled, and when.</param>
	sealed record Throw( string Name, Gear Gear, string Title, float Ready, float Lift, params (float Time, string Sound)[] Sounds );

	static Throw[] Throws =>
	[
		new( "fraggrenade", Gear.Frag, "Mk 2 Frag Grenades", 0.18f, 5, (0.15f, "grenade_pull_pin") ),
		new( "stielhandgranate", Gear.Stick, "Stielhandgranaten", 0.3f, 0, (0.15f, "grenade_pull_pin") ),
		new( "molotov", Gear.Molotov, "Molotov Cocktails", 0.2f, 0, (0.1f, "weap_molotov_flick_open"), (0.6f, "weap_molotov_light") ),
		new( FireId, Gear.Fire, "Fire", 0, 0 ),
		new( "zombie_cymbal_monkey", Gear.Monkey, "Monkey Bombs", 0.1f, 0 ),
		new( "mine_bouncing_betty", Gear.Betty, "Bouncing Betties", 0, 0 )
	];

	/// <summary>Weapons for the game, but all they do is one animation: a bottle for each perk, and what people do while the Pack-a-Punch works.</summary>
	static string[] Drinks => ["zombie_perk_bottle_jugg", "zombie_perk_bottle_revive", "zombie_perk_bottle_sleight", "zombie_perk_bottle_doubletap", "zombie_knuckle_crack"];
	public static bool IsDrink( ZoneWeapon weapon ) => Drinks.Contains( weapon.Name );

	public static bool IsThrown( ZoneWeapon weapon ) => weapon.ViewModel is not null && Throws.Any( x => x.Name == weapon.Name );
	/// <summary>How knives look from outside.</summary>
	public static string[] BladeModels => [KnifeWorld, BowieModel];

	public Gear Gear { get; private init; }
	public bool IsBlade => Gear is Gear.Knife or Gear.Bowie;
	/// <summary>Players can pick it.</summary>
	public bool IsGear => Gear is not (Gear.None or Gear.Fire) && !IsPart;
	/// <summary>It only exists for something else.</summary>
	public bool IsPart { get; private init; }
	public float Lift { get; private init; }
	/// <summary>How a knife is held while it isn't used, as the game only shows it when it is.</summary>
	public GunKind Rest { get; private init; }

	/// <summary>What else it shows, so its pictures can be ready.</summary>
	public string[] GearEffects => Gear switch
	{
		Gear.Frag or Gear.Stick => Grenade.Blasts,
		Gear.Molotov => ["weapon/molotov/fx_molotov_burn_trail", FlameStream.Burning],
		Gear.Monkey => [Grenade.Glow],
		Gear.Betty => [BouncingBetty.Trail, BouncingBetty.Blast],
		_ => []
	};

	/// <param name="thrown">The game's own descriptions of what gets thrown.</param>
	public static IEnumerable<GunKind> AllGear( GameMount host, Dictionary<string, ZoneWeapon> thrown, Dictionary<string, (string Zone, ZoneModel Model)> models, Dictionary<string, ModelPiece[]> worldPieces, Dictionary<string, (string Zone, ZoneAnimation Animation)> animations )
	{
		if ( !models.TryGetValue( Arms, out var arms ) ) yield break;

		foreach ( var what in Throws )
		{
			if ( !thrown.TryGetValue( what.Name, out var weapon ) || GunClip.FindPull( weapon, animations ) is not { Animation: not null } pull ) continue;
			var clips = GunClip.FindAll( weapon, animations );
			if ( !clips.ContainsKey( GunAction.Fire ) ) continue;
			var pulled = GunClip.Part( weapon, pull, what.Ready, 1 );
			clips[GunAction.Pull] = pulled with { Cues = pulled.Cues.Concat( what.Sounds ).OrderBy( x => x.Item1 ).ToArray() };
			// The others only come out to be thrown, so what they do before that has to do
			if ( what.Ready > 0 )
			{
				clips[GunAction.Idle] = GunClip.Part( weapon, pull, what.Ready, what.Ready );
				clips[GunAction.Raise] = GunClip.Part( weapon, pull, 0, what.Ready, weapon.RaiseTime );
				clips.Remove( GunAction.EmptyIdle );
			}
			clips.Remove( GunAction.FirstRaise );
			if ( Make( what.Gear, what.Title, weapon, clips, HandBone, lift: what.Lift ) is { } kind ) yield return kind;
		}

		foreach ( var name in Drinks )
		{
			if ( !thrown.TryGetValue( name, out var weapon ) ) continue;
			var clips = GunClip.FindAll( weapon, animations );
			// Someone who gets a weapon always sees the longer way to raise it
			if ( (clips.GetValueOrDefault( GunAction.FirstRaise ) ?? clips.GetValueOrDefault( GunAction.Raise )) is not { } drink ) continue;
			var skeleton = new GunSkeleton().Add( Arms, arms.Model.Bones, null );
			var parts = new Dictionary<string, (string Zone, ZoneModel Model)>( StringComparer.OrdinalIgnoreCase ) { [Arms] = arms };
			// Nobody needs a bottle to crack their knuckles
			if ( weapon.ViewModel is not null && models.TryGetValue( weapon.ViewModel, out var bottle ) )
			{
				skeleton = skeleton.Add( weapon.ViewModel, bottle.Model.Bones, HandBone );
				parts[weapon.ViewModel] = bottle;
			}
			yield return new() { _host = host, Weapon = weapon, Title = name, Gear = Gear.Drink, IsPart = true, Clips = new() { [GunAction.Raise] = drink }, _view = skeleton, _viewParts = parts };
		}

		foreach ( var (id, gear, title, view, world, damage, swing) in new[] { (KnifeId, Gear.Knife, "Knife", KnifeModel, KnifeWorld, KnifeDamage, "viewmodel_knife_"), (BowieId, Gear.Bowie, "Bowie Knife", BowieModel, BowieModel, BowieDamage, "viewmodel_bowie_") } )
		{
			if ( !animations.TryGetValue( $"{swing}slash", out var slash ) || !animations.TryGetValue( $"{swing}stick", out var stab ) || !animations.TryGetValue( Flourish, out var flourish ) ) continue;
			ZoneWeapon named( string name ) => new()
			{
				Name = name,
				ViewModel = view,
				WorldModel = world,
				MeleeDamage = damage,
				RaiseTime = KnifeRaise,
				FirstRaiseTime = gear == Gear.Bowie ? flourish.Animation.Duration : KnifeRaise,
				AimFov = Gun.GameFov,
				Idle = (80, 1),
				// These sounds have the names that the animations call out
				AnimationSounds = new[] { slash, stab, flourish }.SelectMany( x => x.Animation.Events ).Select( x => x.Name ).Where( x => x != "end" ).Distinct().ToDictionary( x => x, StringComparer.OrdinalIgnoreCase )
			};

			var weapon = named( id + InHandSuffix );
			var held = new Dictionary<GunAction, GunClip> { [GunAction.Idle] = GunClip.Part( weapon, flourish, InHand, InHand ), [GunAction.Raise] = GunClip.Part( weapon, flourish, 0, InHand, KnifeRaise ) with { Cues = [] } };
			// Only the Bowie knife is something to be proud of
			if ( gear == Gear.Bowie ) held[GunAction.FirstRaise] = GunClip.Part( weapon, flourish, 0, 1 );
			if ( Make( gear, title, weapon, held, HandBone, part: true ) is not { } rest ) continue;
			yield return rest;
			weapon = named( id );
			if ( Make( gear, title, weapon, new() { [GunAction.Slash] = GunClip.Part( weapon, slash, 0, 1 ), [GunAction.Stab] = GunClip.Part( weapon, stab, 0, 1 ) }, KnifeBone, rest ) is { } kind ) yield return kind;
		}

		GunKind Make( Gear gear, string title, ZoneWeapon weapon, Dictionary<GunAction, GunClip> clips, string bone, GunKind rest = null, bool part = false, float lift = 0 )
		{
			if ( !models.TryGetValue( weapon.ViewModel, out var view ) || weapon.WorldModel is null || !models.TryGetValue( weapon.WorldModel, out var world ) || !worldPieces.TryGetValue( weapon.WorldModel, out var pieces ) || pieces.Length == 0 ) return null;
			return new()
			{
				_host = host,
				Weapon = weapon,
				Title = title,
				Gear = gear,
				Rest = rest,
				Lift = lift,
				IsPart = part || gear == Gear.Fire,
				Clips = clips,
				_view = new GunSkeleton().Add( Arms, arms.Model.Bones, null ).Add( weapon.ViewModel, view.Model.Bones, bone ),
				_viewParts = new( StringComparer.OrdinalIgnoreCase ) { [Arms] = arms, [weapon.ViewModel] = view },
				_world = new GunSkeleton().Add( weapon.WorldModel, world.Model.Bones, null ),
				_worldPieces = pieces,
				WorldBounds = BBox.FromBoxes( pieces.Select( x => x.Bounds ) ),
				WorldMuzzle = global::Transform.Zero
			};
		}
	}
}

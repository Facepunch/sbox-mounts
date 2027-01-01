using IWEngine.ModernWarfare2.Formats;
using Sandbox.Animation;

namespace IWEngine.ModernWarfare2;

/// <summary>What sort of thing a gun is.</summary>
enum GunSort { None, Guns, Attachments, Launchers, Grenades, Knives }

/// <summary>A gun from the game: what it's made of, and the resources that come from it.</summary>
sealed partial class GunKind : IGunInfo
{
	const string Multiplayer = "_mp";
	const int BulletType = 0, ProjectileType = 2, ShieldType = 3, GrenadeClass = 6, RocketClass = 7, AltInventory = 3;
	/// <summary>Guns that only the campaign has, and what they are called here.</summary>
	static Dictionary<string, string> GuestNames => new()
	{
		["m4_sd_cloth"] = "M4A1 Cloth Wrap",
		["dragunov"] = "Dragunov",
		["dragunov_arctic"] = "Dragunov Arctic",
		["dragunov_woodland"] = "Dragunov Woodland",
		["m40a3"] = "M40A3",
		["remington700"] = "R700",
		["m60e4"] = "M60E4",
		["winchester1200"] = "W1200",
		["colt45"] = "M1911",
		["uzi_sd"] = "Mini-Uzi SD",
		["g36c_reflex"] = "G36C Red Dot Sight",
		["masada_silencer_mt_camo_on"] = "ACR Arctic Silencer",
		["masada_silencer_mt_dust_on"] = "ACR Desert Silencer",
		["masada_silencer_mt_black_on"] = "ACR Black Silencer",
		["kriss_acog_silencer"] = "Vector Black ACOG Scope"
	};
	/// <summary>Versions of a gun with a look of their own, and the gun they are made of.</summary>
	static Dictionary<string, string> Variants => new()
	{
		["m4_sd_cloth"] = "m4_mp",
		["masada_silencer_mt_camo_on"] = "masada_mp",
		["masada_silencer_mt_dust_on"] = "masada_mp",
		["masada_silencer_mt_black_on"] = "masada_mp",
		["kriss_acog_silencer"] = "kriss_mp",
		["uzi_sd"] = "uzi_mp",
		["dragunov_arctic"] = "dragunov",
		["dragunov_woodland"] = "dragunov"
	};
	/// <summary>The gun that this is a special version of, or null.</summary>
	public static string BaseOf( string name ) => name is null ? null : Variants.GetValueOrDefault( name );
	public static string[] VariantsOf( string name ) => Variants.Where( x => x.Value == name ).Select( x => x.Key ).ToArray();
	/// <summary>First-person arms, whose bones all guns are held by.</summary>
	public const string Arms = "viewmodel_base_viewhands";
	/// <summary>What the knife is called here when it's by itself.</summary>
	public const string KnifeId = "knife";
	/// <summary>One of these moves to bring the sights in front of the eye.</summary>
	static string[] AimBones => ["tag_ads", "tag_torso"];

	public ZoneWeapon Weapon { get; private init; }
	public string Id => Weapon.Name;
	public string Title { get; private init; }
	public GunSort Sort { get; private init; }
	public Dictionary<GunAction, GunClip> Clips { get; private init; }
	/// <summary>Where the arms and gun go to look down the sights. It starts from where they are held at the hip.</summary>
	public Transform[] AimPath { get; private set; } = [];
	public BBox WorldBounds { get; private init; }
	public Transform WorldMuzzle { get; private init; }
	public GunTracer Tracer { get; private init; }

	/// <summary>How long it takes to reload, or to take out another.</summary>
	public float ReloadTime => GunClip.IsSpent( Weapon ) ? Clips.GetValueOrDefault( GunAction.Reload )?.Length ?? Weapon.RaiseTime : Weapon.ReloadTime;
	public int StartAmmo => GunClip.IsSpent( Weapon ) ? Math.Max( SpentSpares, Weapon.StartAmmo ) : Weapon.StartAmmo;
	const int SpentSpares = 3;

	public bool IsKnife => Id == KnifeId;
	public bool IsGrenade => Weapon.IsGrenade;
	/// <summary>It goes on for as long as the trigger is held.</summary>
	public bool IsAutomatic => Burst == 0;
	/// <summary>It's aimed through a screen, which the game's campaign draws by itself.</summary>
	public bool HasScreen => Id == "javelin_mp";
	/// <summary>It shows on a screen whose heart beats nearby.</summary>
	public bool HasSensor => Frame.View.Find( "tag_screen_tl" ) >= 0 && !Weapon.HiddenBones.Contains( "tag_heartbeat", StringComparer.OrdinalIgnoreCase );
	public bool Launches => Weapon.Type == ProjectileType;
	public bool EjectsBrass => Frame.View.Find( "tag_brass" ) >= 0;
	/// <summary>What it shoots drops like something that was thrown.</summary>
	public bool Lobs => Launches && Weapon.Class == GrenadeClass;
	public Hold Hold => IsKnife ? Hold.Hands : IsShield ? Hold.Shield : IsPair ? Hold.Pair : Id == ThrowingKnife ? Hold.Knife : IsGrenade ? Hold.Grenade : Launches && !Lobs ? Hold.Launcher : Weapon.IsPistol || Weapon.OneHandOnly ? Hold.Pistol : Weapon.Class == 2 ? Hold.MachineGun : Hold.Rifle;
	bool IGunInfo.IsBolt => Weapon.BoltAction;
	float IGunInfo.MoveScale => Weapon.MoveScale;
	string IGunInfo.WorldFlash => Weapon.WorldFlash;
	string IGunInfo.WorldShell => Launches ? null : Weapon.WorldBrass;
	bool IGunInfo.HidesFlash => Weapon.Silenced || Effects.Has( Weapon.WorldFlash );
	public Reticle Reticle => new( Weapon.ReticleCenter, MathF.Max( 4, Weapon.ReticleCenterSize ), Weapon.ReticleSide, MathF.Max( 4, Weapon.ReticleSideSize ), Weapon.ReticleGap );
	public GunNumbers Numbers => new( Weapon.ClipSize, Weapon.Segmented, Weapon.ReloadTime, Weapon.ReloadEmptyTime, Weapon.ReloadStartTime, Weapon.ReloadEndTime, Weapon.FireTime, Weapon.RechamberTime, Weapon.MeleeTime, Weapon.MeleeDamage, Weapon.AimSpread, Weapon.Pellets, Weapon.ProjectileSpeed,
		Weapon.Class is 2 or 3 ? 500 : Weapon.IsPistol ? 350 : Weapon.Scope is not null ? 2200 : 1000, Weapon.IsShotgun ? MathF.Max( 500, Weapon.MaxRange ) : float.MaxValue );
	Task<Model> IGunInfo.LoadWorldAsync() => LoadWorldAsync();
	/// <summary>How many shots each pull of the trigger is good for, or 0 when it goes on.</summary>
	public int Burst => Weapon.FireType is >= 2 and <= 4 ? Weapon.FireType : Weapon.FireType is 1 or 5 ? 1 : 0;
	/// <summary>It under its barrel, or null.</summary>
	public string Other => Sort == GunSort.None && Parts.Extras.Length == 0 || IsGuest( Weapon ) ? null : Weapon.Other;
	/// <summary>Which row of the game's effects its hits have.</summary>
	public int HitRow => Weapon.Impact switch { 1 => Ground.Small, 3 => Ground.Piercing, 4 => Ground.Pellets, _ => Ground.Large };

	/// <summary>Its models and animations, which it has in common with those that have other attachments.</summary>
	public GunFrame Frame { get; private init; }
	(string Zone, ZoneAnimation Animation) _aim;
	/// <summary>What it's called without attachments, and those that are on it.</summary>
	public (string Gun, string[] Extras) Parts { get; private init; }
	/// <summary>What the left hand does for those that are held in pairs, or null.</summary>
	public Dictionary<GunAction, GunClip> LeftClips { get; private init; }
	/// <summary>The gun and arms of the left hand, which are another model with other animations.</summary>
	public GunFrame LeftFrame { get; private init; }
	public string LeftGraphPath { get; private init; }
	public bool IsPair => LeftClips is not null;
	public bool IsShield => Weapon.Type == ShieldType;

	/// <summary>The grenades that can be thrown by hand.</summary>
	static string[] Thrown => [Frag, Semtex, ThrowingKnife, "flash_grenade_mp", "concussion_grenade_mp", "smoke_grenade_mp", C4, Claymore, Flare, .. Markers];
	/// <summary>Smoke that tells where a crate should come down.</summary>
	static string[] Markers => ["airdrop_marker_mp", "airdrop_mega_marker_mp", "airdrop_sentry_marker_mp"];
	internal static bool IsMarker( string name ) => Markers.Contains( name );
	/// <summary>What is in the hands while someone calls for one of their rewards.</summary>
	internal static bool IsDevice( string name ) => name?.StartsWith( "killstreak_" ) == true;
	public const string Flare = "flare_mp";
	internal static bool IsHandy( string name ) => IsDevice( name ) || IsMarker( name ) || name == Flare;
	public const string C4 = "c4_mp", Claymore = "claymore_mp", Semtex = "semtex_mp", ThrowingKnife = "throwingknife_mp", Shield = "riotshield_mp";
	/// <summary>It stays where it was put until something sets it off.</summary>
	public bool IsCharge => Id is C4 or Claymore;
	public const string Frag = "frag_grenade_mp";

	/// <summary>What everyone can start a match with.</summary>
	public static string[] Choices => ["m4_mp", "famas_mp", "scar_mp", "tavor_mp", "fal_mp", "m16_mp", "masada_mp", "fn2000_mp", "ak47_mp", "mp5k_mp", "ump45_mp", "kriss_mp", "p90_mp", "uzi_mp", "sa80_mp", "rpd_mp", "mg4_mp", "aug_mp", "m240_mp", "cheytac_mp", "barrett_mp", "wa2000_mp", "m21_mp", Shield];
	/// <summary>Bots have no use for a shield.</summary>
	public static string[] BotChoices => [.. Choices.Where( x => x != Shield )];
	public static string[] SideChoices => ["pp2000_mp", "glock_mp", "beretta393_mp", "tmp_mp", "spas12_mp", "aa12_mp", "striker_mp", "ranger_mp", "m1014_mp", "model1887_mp", "usp_mp", "coltanaconda_mp", "beretta_mp", "deserteagle_mp", "deserteaglegold_mp", "at4_mp", "m79_mp", "stinger_mp", "javelin_mp", "rpg_mp"];
	public static string PistolOf( string nation ) => nation switch { "american" or "seal" => "beretta_mp", "taskforce" => "usp_mp", _ => "deserteagle_mp" };
	/// <summary>The grenade that comes with a gun besides the usual one, like in the game's own classes.</summary>
	public static string SpecialWith( GunKind gun ) => gun?.Weapon.Class switch { 1 => "smoke_grenade_mp", 2 => "flash_grenade_mp", 3 => "flash_grenade_mp", _ => "concussion_grenade_mp" };

	/// <summary>What the game hands out when it can't find a gun. Only the spawn menu has it.</summary>
	const string Placeholder = "defaultweapon_mp";

	/// <summary>Whether players can hold it. What's under a barrel counts as well.</summary>
	public static bool IsGun( ZoneWeapon weapon ) => weapon.ViewModel is not null && weapon.WorldModel is not null && (Thrown.Contains( weapon.Name ) || IsDevice( weapon.Name ) || weapon.Name == Shield
		|| weapon.Type is BulletType or ProjectileType && weapon.Class <= RocketClass && weapon.Name is not ("gl_mp" or "onemanarmy_mp" or "artillery_mp" or "stealth_bomb_mp" or "destructible_car" or "none") && !weapon.Name.StartsWith( "ac130" ) && !weapon.Name.StartsWith( "heli" ) && !weapon.Name.StartsWith( "remotemissile" ) && !weapon.Name.StartsWith( "harrier" ));

	public static bool IsGuest( ZoneWeapon weapon ) => GuestNames.ContainsKey( weapon.Name );

	/// <summary>Every gun there is, and the knife by itself.</summary>
	public static GunKind[] All( GameMount host, GunParts parts )
	{
		var tracers = new Dictionary<string, GunTracer>();
		var frames = new Dictionary<string, GunFrame>();
		var found = new List<GunKind>();
		var weapons = parts.Weapons.Select( x => x.Weapon ).DistinctBy( x => x.Name ).ToArray();
		var names = weapons.Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		string plain( string name ) => name.EndsWith( Multiplayer ) ? name[..^Multiplayer.Length] : name;
		// Those without attachments first, as the others are made of the same
		foreach ( var weapon in weapons.OrderBy( x => x.Inventory == AltInventory ).ThenBy( x => plain( x.Name ).Count( y => y == '_' ) ) )
		{
			var clips = GunClip.FindAll( weapon, parts );
			if ( !clips.ContainsKey( GunAction.Idle ) || !clips.ContainsKey( GunAction.Fire ) && weapon.Type != ShieldType && !IsDevice( weapon.Name ) ) continue;
			bool under = weapon.Inventory == AltInventory;
			// Names are the gun, and then its attachments in the order of the alphabet
			var (gun, extras) = (plain( weapon.Name ), Array.Empty<string>());
			if ( !under && !IsGuest( weapon ) && gun.Split( '_' ) is { Length: > 1 } cut && names.Contains( cut[0] + Multiplayer ) ) (gun, extras) = (cut[0], cut[1..]);
			if ( !frames.TryGetValue( GunFrame.KeyOf( weapon ), out var frame ) )
			{
				var id = plain( weapon.Name );
				if ( GunFrame.Make( host, parts, id, weapon ) is not { } made ) continue;
				frames[GunFrame.KeyOf( weapon )] = frame = made;
			}
			// The game's names have the attachments in them only for some
			var title = parts.TextOf( parts.Weapons.Find( x => x.Weapon.Name.Equals( gun + Multiplayer, StringComparison.OrdinalIgnoreCase ) ).Weapon?.Title ?? weapon.Title ) ?? gun.ToUpperInvariant();
			if ( weapon.Name == Placeholder ) title = "Default Weapon";
			else if ( GuestNames.TryGetValue( weapon.Name, out var guest ) ) title = guest;
			else if ( under ) title = weapon.Class == GrenadeClass ? "Grenade Launcher" : "Shotgun";
			else if ( extras.Length > 0 ) title = $"{title} {string.Join( " + ", extras.Select( parts.TitleOfExtra ) )}";
			var left = extras.Contains( "akimbo" ) ? GunClip.FindAll( weapon, parts, true ) : null;
			GunFrame leftFrame = null;
			if ( left is { Count: > 0 } && !frames.TryGetValue( $"{GunFrame.KeyOf( weapon )}|left", out leftFrame ) ) frames[$"{GunFrame.KeyOf( weapon )}|left"] = leftFrame = GunFrame.Make( host, parts, $"{frame.Id}_left", weapon, "tag_weapon_left" );
			if ( leftFrame is null ) left = null;
			var tracer = weapon.Tracer is { Material: not null } streak && weapon.Type == BulletType ? tracers.TryGetValue( streak.Name, out var known ) ? known : tracers[streak.Name] = new GunTracer( streak.Material.Name, streak.Width, streak.Speed, streak.Length ) : null;
			found.Add( new()
			{
				Weapon = weapon,
				Title = title,
				Clips = clips,
				LeftClips = left,
				LeftFrame = leftFrame,
				_aim = GunClip.FindAim( weapon, parts ),
				Tracer = tracer,
				Parts = (gun, extras),
				Frame = frame,
				GraphPath = frame.Join( weapon, clips.Values ),
				LeftGraphPath = left is null ? null : leftFrame.Join( weapon, left.Values ),
				Sort = under || IsHandy( weapon.Name ) ? GunSort.None : weapon.IsGrenade ? GunSort.Grenades : extras.Length > 1 ? GunSort.None : extras.Length == 1 ? GunSort.Attachments : weapon.Type == ProjectileType ? GunSort.Launchers : weapon.Type == ShieldType ? GunSort.Knives : GunSort.Guns,
				WorldBounds = frame.WorldBounds,
				WorldMuzzle = frame.World.PlaceOf( "tag_flash" )
			} );
		}
		if ( MakeKnife( host, parts, found ) is { } single ) found.Add( single );
		return found.ToArray();
	}

	/// <summary>The knife that comes with every gun, for those who want nothing else.</summary>
	static GunKind MakeKnife( GameMount host, GunParts parts, List<GunKind> guns )
	{
		if ( guns.FirstOrDefault( x => x.Weapon.Name == "m4_mp" && x.Frame.Blade is not null ) is not { Weapon: { KnifeModel: { } inside, KnifeWorldModel: { } outside } gun } of ) return null;
		var clips = of.Clips.Where( x => x.Key is GunAction.Slash or GunAction.Stab ).ToDictionary( x => x.Key, x => x.Value );
		var weapon = new ZoneWeapon
		{
			Name = KnifeId,
			ViewModel = inside,
			WorldModel = outside,
			ViewModels = [inside],
			WorldModels = [outside],
			MeleeDamage = gun.MeleeDamage,
			MeleeTime = gun.MeleeTime,
			MeleeDelay = gun.MeleeDelay,
			ChargeTime = gun.ChargeTime,
			ChargeDelay = gun.ChargeDelay,
			SwipeSound = gun.SwipeSound,
			StabSound = gun.StabSound,
			AimFov = Held.GameFov,
			RaiseTime = 0.3f,
			AnimationSounds = gun.AnimationSounds
		};
		if ( clips.Count == 0 || GunFrame.Make( host, parts, KnifeId, weapon, "tag_knife_attach" ) is not { } frame ) return null;
		return new() { Title = "Knife", Sort = GunSort.Knives, Clips = clips, Weapon = weapon, Frame = frame, GraphPath = frame.Join( weapon, clips.Values ), Parts = (KnifeId, []), WorldBounds = frame.WorldBounds };
	}

	public string PrefabPath => $"entities/weapons/{Id}.prefab";
	public string FullPrefabPath => $"mount://{GameMount.Id}/{PrefabPath}";
	string Path( string name ) => $"weapons/{Id}/{name}";
	string Url( string name, string extension ) => $"mount://{GameMount.Id}/{Path( name )}.{extension}";
	public bool HasCamo( int number ) => Frame.HasCamo( number );
	public string WorldModelPath => Frame.WorldPath( 0 );
	public string GraphPath { get; private init; }
	/// <summary>All variants of a gun use the same ammo.</summary>
	string AmmoName => Sort == GunSort.None && Parts.Extras.Length == 0 ? Id : Parts.Gun;
	public string AmmoPath => $"mount://{GameMount.Id}/ammo/{AmmoName}.ammo";
	public string IconPath => $"mount://{GameMount.Id}/ammo/{AmmoName}_icon.vtex";
	public string ScopePath => $"mount://{GameMount.Id}/ammo/{AmmoName}_scope.vtex";

	/// <param name="known">What was listed already.</param>
	public void Register( MountContext context, HashSet<string> known )
	{
		if ( known.Add( $"frame {Frame.Id}" ) ) Frame.Register( context );
		if ( LeftFrame is not null && known.Add( $"frame {LeftFrame.Id}" ) ) LeftFrame.Register( context );
		if ( Sort != GunSort.None || Parts.Extras.Length > 0 || IsHandy( Id ) )
		{
			var prefab = new GunPrefab( this );
			// Sandbox lists everything with this tag on the game's page of its weapons. Attachments and special versions are in the gun menu
			if ( Sort is not (GunSort.None or GunSort.Attachments) && BaseOf( Id ) is null ) prefab.Tags.Add( "weapon" );
			context.Add( ResourceType.PrefabFile, PrefabPath, prefab );
		}
		if ( IsKnife ) return;
		if ( Weapon.Icon is not null && known.Add( IconPath ) ) context.Add( ResourceType.Texture, $"ammo/{AmmoName}_icon", new ImageLoader( Weapon.Icon ) );
		if ( Weapon.Scope is not null && known.Add( ScopePath ) ) context.Add( ResourceType.Texture, $"ammo/{AmmoName}_scope", new ImageLoader( Weapon.Scope ) );
		if ( known.Add( AmmoPath ) ) context.Add( ResourceType.GameResource, $"ammo/{AmmoName}.ammo", new AmmoLoader( this ) );
	}

	/// <summary>Load everything that the first-person view needs without holding up the game.</summary>
	/// <param name="camo">Its colours, or 0 for the usual ones.</param>
	/// <param name="left">For the one in the left hand.</param>
	public async Task<(Model Model, Graph Graph)> LoadViewAsync( int camo = 0, bool left = false )
	{
		var frame = left ? LeftFrame : Frame;
		var model = await frame.LoadAsync( frame.ViewPath( camo ) );
		if ( AimPath.Length == 0 ) await GameTask.RunInThreadAsync( FindAimPath );
		await GameTask.MainThread();
		return (model, await ClipGraph.LoadPreparedAsync( left ? LeftGraphPath : GraphPath ));
	}

	public Task<Model> LoadBladeAsync() => IsKnife ? Task.FromResult<Model>( null ) : Frame.LoadAsync( Frame.BladePath );
	public Task<Model> LoadWorldAsync( int camo = 0 ) => Frame.LoadAsync( Frame.WorldPath( camo ) );
	/// <summary>Show only the attachments that it has.</summary>
	public void Dress( ModelRenderer renderer, bool left = false ) => (left ? LeftFrame : Frame).Dress( renderer, Weapon );

	void FindAimPath()
	{
		if ( _aim.Animation is null || AimBones.Select( x => Frame.Tracks( _aim.Zone, _aim.Animation ).FirstOrDefault( y => y.Bone.Equals( x, StringComparison.OrdinalIgnoreCase ) ) ).FirstOrDefault( x => x is not null ) is not { } aim ) return;
		int at = Frame.View.Find( aim.Bone );
		if ( at < 0 ) return;

		// Everything hangs on this one bone, so moving the whole model does the same
		var bones = Frame.View.Bones;
		var above = bones[at].Parent < 0 ? global::Transform.Zero : bones[bones[at].Parent].Place();
		var (rest, back) = (above.ToLocal( bones[at].Place() ), bones[at].Place().ToLocal( global::Transform.Zero ));
		AimPath = Enumerable.Range( 0, _aim.Animation.LastFrame + 1 ).Select( frame => above.ToWorld( AnimationRig.PoseOf( aim, frame, bones[at], rest ) ).ToWorld( back ) ).ToArray();
	}

	sealed class AmmoLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load() => new BaseAmmoResource { Title = gun.Title, MaxReserve = Math.Max( gun.Weapon.MaxAmmo, gun.Weapon.StartAmmo ) };
	}

	sealed class ImageLoader( ZoneMaterial material ) : ResourceLoader<GameMount>
	{
		protected override object Load() => Host.Materials.LoadImage( material, Path );
	}
}

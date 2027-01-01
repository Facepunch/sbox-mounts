using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>One of the game's guns or grenades, with everything that's needed to hold it.</summary>
sealed class GunKind : IGunInfo
{
	const string Root = "weapons/mp/", Ending = "_mp";
	/// <summary>What nobody can carry, and one that the game never gives to anyone.</summary>
	static string[] Unused => ["turret", "non-player"];
	const string UnusedGrenade = "flashgrenade_mp";
	/// <summary>The gun whose pose shapes the arms.</summary>
	public const string PoseGun = "kar98k_mp";

	readonly GameMount _host;
	AnimationRig _rig;

	/// <summary>The game's name for it, such as "kar98k_mp".</summary>
	public string Id { get; }
	public WeaponFile Weapon { get; }
	public string Title { get; }
	public Dictionary<GunAction, GunClip> Clips { get; }
	/// <summary>How the whole upper body moves until the sights are up, from where it's held otherwise.</summary>
	public Transform[] AimPath { get; }
	/// <summary>The same gun firing another way, or null.</summary>
	public GunKind Other { get; private set; }
	public bool IsOther { get; private set; }

	public bool IsGrenade => Weapon.IsGrenade;
	public bool Launches => Weapon.IsLauncher;
	public Hold Hold => IsGrenade ? Id.StartsWith( "stiel" ) ? Hold.Stick : Hold.Grenade : Launches || Weapon.IsFlamethrower ? Hold.Launcher : Weapon.IsHeavy ? Hold.Heavy : Weapon.IsSpotter ? Hold.Glasses : Weapon.IsPistol ? Hold.Pistol : Hold.Rifle;
	bool IGunInfo.IsBolt => Weapon.BoltAction;
	float IGunInfo.MoveScale => Weapon.MoveScale;
	string IGunInfo.WorldFlash => Weapon.WorldFlash;
	string IGunInfo.WorldShell => Launches ? null : Weapon.Shell;
	bool IGunInfo.HidesFlash => Effects.Has( Weapon.WorldFlash );
	public Reticle Reticle => new( Weapon["reticleCenter"], Weapon.Number( "reticleCenterSize", 32 ), Weapon["reticleSide"], Weapon.Number( "reticleSideSize", 8 ), Weapon.Number( "reticleMinOfs" ) );
	public GunNumbers Numbers => new( Weapon.ClipSize, Weapon.Segmented, Weapon.ReloadTime, Weapon.ReloadEmptyTime, Weapon.ReloadStartTime, Weapon.ReloadEndTime, Weapon.FireTime, Weapon.RechamberTime, Weapon.MeleeTime, Weapon.MeleeDamage, Weapon.AimSpread, 1, Weapon.ProjectileSpeed,
		Weapon.Class == "smg" ? 500 : Weapon.IsPistol ? 350 : Weapon.HasScope ? 2200 : 1000 );
	/// <summary>Whether there are more rounds than those in it.</summary>
	public bool HasClip => !IsGrenade && !Weapon.Is( "clipOnly" );
	/// <summary>Whether it's put up in front instead of being aimed.</summary>
	public bool Deploys => Weapon.IsHeavy || Weapon.IsSpotter;
	/// <summary>It calls for artillery.</summary>
	public bool Strikes => Weapon.ExplosionKind == "artillery";
	/// <summary>Whether the trigger can be held.</summary>
	public bool IsAutomatic => !Weapon.SemiAuto && !Weapon.BoltAction && !IsGrenade && !Launches && !Weapon.IsSpotter;

	/// <summary>Guns that the expansion changed are there in both ways.</summary>
	readonly string _folder;
	public string ViewModelPath => $"mount://{GameMount.Id}/{_folder}/view.vmdl";
	public string GraphPath => $"mount://{GameMount.Id}/{_folder}/view.ag";
	public string AmmoPath => $"mount://{GameMount.Id}/ammo/{AmmoName}.ammo";
	public string AmmoName => (Weapon.AmmoName ?? Id).ToLowerInvariant();
	public string PrefabPath => $"weapons/{Id}";
	public string FullPrefabPath => $"mount://{GameMount.Id}/{PrefabPath}.prefab";
	public string WorldModelPath => _host.FindModel( Weapon.WorldModel );

	/// <summary>Whose soldiers have it in their hands when a match starts, or null when it's only found.</summary>
	public string Nation => Id[..^Ending.Length] switch
	{
		"m1carbine" or "m1garand" or "thompson" or "bar" or "springfield" or "fraggrenade" or "colt" or "mg30cal" or "bazooka" => "american",
		"enfield" or "sten" or "bren" or "mk1britishfrag" or "webley" or "sten_silenced" => "british",
		"mosin_nagant" or "ppsh" or "mosin_nagant_sniper" or "rgd-33russianfrag" or "svt40" or "dp28" or "tt33" => "russian",
		_ => "german"
	};

	/// <summary>What the game's scripts let each side choose from, in their order.</summary>
	/// <param name="newer">By the rules of United Offensive, or whether those count right now.</param>
	public static string[] ChoicesOf( string nation, bool? newer = null ) => newer ?? Expansion.IsOn ? nation switch
	{
		"american" => ["m1carbine_mp", "m1garand_mp", "thompson_mp", "bar_mp", "springfield_mp", "mg30cal_mp"],
		"british" => ["enfield_mp", "sten_mp", "bren_mp", "springfield_mp", "mg30cal_mp"],
		"russian" => ["mosin_nagant_mp", "svt40_mp", "ppsh_mp", "mosin_nagant_sniper_mp", "dp28_mp"],
		_ => ["kar98k_mp", "gewehr43_mp", "mp40_mp", "mp44_mp", "kar98k_sniper_mp", "mg34_mp"]
	} : nation switch
	{
		"american" => ["m1carbine_mp", "m1garand_mp", "thompson_mp", "bar_mp", "springfield_mp"],
		"british" => ["enfield_mp", "sten_mp", "bren_mp", "springfield_mp"],
		"russian" => ["mosin_nagant_mp", "ppsh_mp", "mosin_nagant_sniper_mp"],
		_ => ["kar98k_mp", "mp40_mp", "mp44_mp", "kar98k_sniper_mp"]
	};
	public static string PistolOf( string nation ) => Expansion.IsOn ? nation switch { "american" => "colt_mp", "british" => "webley_mp", "russian" => "tt33_mp", _ => "luger_mp" } : nation is "american" or "british" ? "colt_mp" : "luger_mp";
	public static string GrenadeOf( string nation ) => nation switch { "american" => "fraggrenade_mp", "british" => "mk1britishfrag_mp", "russian" => "rgd-33russianfrag_mp", _ => "stielhandgranate_mp" };
	/// <summary>Those with faster guns get fewer grenades, and snipers only one.</summary>
	public static int GrenadesWith( string gun ) => gun switch
	{
		"m1carbine_mp" or "m1garand_mp" or "enfield_mp" or "mosin_nagant_mp" or "kar98k_mp" => 3,
		"springfield_mp" or "mosin_nagant_sniper_mp" or "kar98k_sniper_mp" => 1,
		_ => 2
	};

	GunKind( GameMount host, WeaponFile weapon, bool newer )
	{
		(_host, Weapon, Id, _folder) = (host, weapon, weapon.Name, $"weapons/{weapon.Name}{(newer ? "_uo" : "")}");
		Title = host.TextOf( weapon.DisplayName ) ?? Id;
		Clips = GunClip.FindAll( host, weapon );
		var aim = AimTrack();
		if ( aim?.Offsets is null || aim.Rotations is null )
		{
			AimPath = [];
			return;
		}
		int last = host.ReadAnimation( weapon["adsUpAnim"] ).LastFrame;
		var path = Enumerable.Range( 0, last + 1 ).Select( x => new Transform( aim.OffsetAt( x ).ToVector(), aim.RotationAt( x ).ToRotation().Normal ) ).ToArray();
		// Everything hangs from this one, which has its first place already but not how that is turned
		var start = new Transform( _root = path[0].Position );
		AimPath = path.Select( x => x.ToWorld( start.ToLocal( global::Transform.Zero ) ) ).ToArray();
	}

	Vector3 _root;
	readonly Dictionary<string, Transform[]> _roots = [];

	/// <summary>
	/// The newer guns' other animations also move what everything hangs from, and the game goes halfway between those and the one
	/// for aiming.
	/// </summary>
	/// <param name="aimed">Where the animation for aiming alone would have it.</param>
	/// <param name="share">How far that clip is.</param>
	public Transform Halfway( Transform aimed, string clip, float share )
	{
		if ( !_roots.TryGetValue( clip, out var path ) ) _roots[clip] = path = RootPath( clip );
		if ( path.Length == 0 ) return aimed;
		float at = share * (path.Length - 1);
		int frame = Math.Min( (int)at, path.Length - 1 );
		var own = global::Transform.Lerp( path[frame], path[Math.Min( frame + 1, path.Length - 1 )], at - frame, true );
		return global::Transform.Lerp( own, aimed.ToWorld( new Transform( _root ) ), 0.5f, true ).ToWorld( own.ToLocal( global::Transform.Zero ) );
	}

	Transform[] RootPath( string clip )
	{
		if ( _host.ReadAnimation( clip ) is not { } animation || animation.Tracks.FirstOrDefault( x => x.Bone == "tag_torso" ) is not { } track ) return [];
		return Enumerable.Range( 0, animation.LastFrame + 1 ).Select( x => new Transform( track.Offsets is null ? _root : track.OffsetAt( x ).ToVector(), track.Rotations is null ? Rotation.Identity : track.RotationAt( x ).ToRotation().Normal ) ).ToArray();
	}

	/// <summary>
	/// The animations of what launches rockets leave the hole in the sight a bit off the middle, where it's no use. This is how far
	/// to move it so that shots go where the hole is.
	/// </summary>
	public Vector3 SightNudge => Id switch { "bazooka_mp" => new( 0, 3.3f, -1.05f ), "panzerschreck_mp" => new( 0, -1.24f, -1.75f ), _ => Launches && !HasClip ? new( 0, 0.555f, 0.68f ) : Vector3.Zero };

	AnimTrack AimTrack() => !Deploys && !Weapon.IsFlamethrower && Weapon["adsUpAnim"] is { } name ? _host.ReadAnimation( name )?.Tracks.FirstOrDefault( x => x.Bone == "tag_torso" ) : null;

	/// <summary>The models have all of their bones in one spot, and the animations say where they go.</summary>
	Dictionary<string, Vec3> Offsets()
	{
		var places = new Dictionary<string, Vec3>();
		if ( Clips.TryGetValue( GunAction.Idle, out var idle ) )
			foreach ( var track in _host.ReadAnimation( idle.Name ).Tracks.Where( x => x.Offsets is { Count: > 0 } ) ) places[track.Bone] = track.OffsetAt( 0 );
		if ( AimTrack() is { Offsets: { } } aim ) places["tag_torso"] = aim.OffsetAt( 0 );
		return places;
	}

	/// <summary>The arms' bones with the gun on them. The arms themselves are a model of their own, as everyone has others.</summary>
	Assembly Build( GameMount host ) => new Assembly().Add( host, Weapon["handModel"] ?? "viewmodel_hands_new", Offsets(), false ).Add( host, Weapon.ViewModel, Offsets(), onto: "tag_weapon" );

	/// <summary>Arms by themselves, which move with a gun's bones.</summary>
	public Assembly BuildHands( GameMount host, string hands ) => new Assembly().Add( host, hands, Offsets() );

	/// <summary>Where shots come out of the gun as others see it.</summary>
	public Transform WorldMuzzle => _host.ReadShape( Weapon.WorldModel ) is { } shape && Array.FindIndex( shape.Bones, x => x.Name == "tag_flash" ) is >= 0 and var i ? BoneSpot.Of( shape.Bones )[i].ToTransform() : new Transform( new Vector3( 24, 0, 2 ) );

	/// <summary>How big it is as it lies around.</summary>
	public BBox WorldBounds => field.Size.Length > 0 ? field : field = Measure();
	BBox Measure()
	{
		if ( _host.ReadShape( Weapon.WorldModel ) is not { } shape || _host.ReadPieces( shape, BoneSpot.Of( shape.Bones ), null ) is not { Length: > 0 } pieces ) return BBox.FromPositionAndSize( 0, 12 );
		return pieces.Select( x => x.Bounds ).Aggregate( ( a, b ) => a.AddBBox( b ) );
	}

	/// <param name="newer">Only those that United Offensive has its own version of.</param>
	public static Dictionary<string, GunKind> ReadAll( GameMount host, bool newer )
	{
		var all = new Dictionary<string, GunKind>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in host.FilesIn( Root ).Where( x => !newer || host.HasNewer( x ) && !host.IsNewer( x ) ).Order( StringComparer.OrdinalIgnoreCase ).ToArray() )
		{
			var weapon = new WeaponFile( file[Root.Length..].ToLowerInvariant(), host.ReadFile( file, newer ) );
			if ( !Unused.Contains( weapon.Class ) && weapon.Name != UnusedGrenade && weapon.ViewModel is not null && weapon.WorldModel is not null ) all[weapon.Name] = new( host, weapon, newer );
		}
		foreach ( var gun in all.Values.Where( x => x.Weapon.AltWeapon is not null ) ) gun.Other = all.GetValueOrDefault( gun.Weapon.AltWeapon );
		foreach ( var gun in all.Values ) gun.IsOther = gun.Other is not null && gun.Id is var id && (id.Contains( "_semi" ) || id.Contains( "_slow" ));
		return all;
	}

	public void Register( MountContext context )
	{
		_rig = new( _host, _folder, () => Build( _host ).Bones, Offsets );
		_rig.Register( context, Clips.Values.Select( x => x.Name ).Distinct() );
		context.Add( ResourceType.Model, $"{_folder}/view", new AssemblyLoader( Build, false ) );
		var clips = Clips.Values.Select( x => x.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (x, _rig.ClipPath( x )) ).ToArray();
		context.Add( ResourceType.AnimationGraph, $"{_folder}/view", new ClipGraph( _rig.SkeletonPath, clips, x => 0.05f, () => _ = _rig.Bones ) );
	}

	public async Task<(Model, Sandbox.Animation.Graph)> LoadViewAsync()
	{
		var model = await PreparedModel.LoadAsync( ViewModelPath );
		return (model, await ClipGraph.LoadPreparedAsync( GraphPath ));
	}

	public Task<Model> LoadWorldAsync() => PreparedModel.LoadAsync( WorldModelPath );
}

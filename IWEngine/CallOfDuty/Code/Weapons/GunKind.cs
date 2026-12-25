using CallOfDuty.Formats;

namespace CallOfDuty;

/// <summary>One of the game's guns or grenades, with everything that's needed to hold it.</summary>
sealed class GunKind
{
	const string Root = "weapons/mp/", Ending = "_mp", Turret = "turret";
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
	/// <summary>Whether the trigger can be held.</summary>
	public bool IsAutomatic => !Weapon.SemiAuto && !Weapon.BoltAction && !IsGrenade && !Launches;

	public string ViewModelPath => $"mount://{GameMount.Id}/weapons/{Id}/view.vmdl";
	public string GraphPath => $"mount://{GameMount.Id}/weapons/{Id}/view.ag";
	public string AmmoPath => $"mount://{GameMount.Id}/ammo/{AmmoName}.ammo";
	public string AmmoName => (Weapon.AmmoName ?? Id).ToLowerInvariant();
	public string PrefabPath => $"weapons/{Id}";
	/// <summary>Which of the small mounts has the prefab, see <see cref="Shelf"/>.</summary>
	public string FullPrefabPath => $"mount://{(IsGrenade ? GrenadeShelf.Id : GunShelf.Id)}/{PrefabPath}.prefab";
	public string WorldModelPath => _host.FindModel( Weapon.WorldModel );

	/// <summary>Whose soldiers have it in their hands when a match starts, or null when it's only found.</summary>
	public string Nation => Id[..^Ending.Length] switch
	{
		"m1carbine" or "m1garand" or "thompson" or "bar" or "springfield" or "fraggrenade" or "colt" => "american",
		"enfield" or "sten" or "bren" or "mk1britishfrag" => "british",
		"mosin_nagant" or "ppsh" or "mosin_nagant_sniper" or "rgd-33russianfrag" => "russian",
		_ => "german"
	};

	/// <summary>What the game's scripts let each side choose from, in their order.</summary>
	public static string[] ChoicesOf( string nation ) => nation switch
	{
		"american" => ["m1carbine_mp", "m1garand_mp", "thompson_mp", "bar_mp", "springfield_mp"],
		"british" => ["enfield_mp", "sten_mp", "bren_mp", "springfield_mp"],
		"russian" => ["mosin_nagant_mp", "ppsh_mp", "mosin_nagant_sniper_mp"],
		_ => ["kar98k_mp", "mp40_mp", "mp44_mp", "kar98k_sniper_mp"]
	};
	public static string PistolOf( string nation ) => nation is "american" or "british" ? "colt_mp" : "luger_mp";
	public static string GrenadeOf( string nation ) => nation switch { "american" => "fraggrenade_mp", "british" => "mk1britishfrag_mp", "russian" => "rgd-33russianfrag_mp", _ => "stielhandgranate_mp" };
	/// <summary>Those with faster guns get fewer grenades, and snipers only one.</summary>
	public static int GrenadesWith( string gun ) => gun switch
	{
		"m1carbine_mp" or "m1garand_mp" or "enfield_mp" or "mosin_nagant_mp" or "kar98k_mp" => 3,
		"springfield_mp" or "mosin_nagant_sniper_mp" or "kar98k_sniper_mp" => 1,
		_ => 2
	};

	GunKind( GameMount host, WeaponFile weapon )
	{
		(_host, Weapon, Id) = (host, weapon, weapon.Name);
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
		var start = new Transform( path[0].Position );
		AimPath = path.Select( x => x.ToWorld( start.ToLocal( global::Transform.Zero ) ) ).ToArray();
	}

	/// <summary>
	/// The Panzerfaust's animation leaves the hole in its raised sight a bit below the middle, where it's no use. This is how far
	/// to move it so that shots go where the hole is.
	/// </summary>
	public Vector3 SightNudge => Launches ? new( 0, 0.555f, 0.68f ) : Vector3.Zero;

	AnimTrack AimTrack() => Weapon["adsUpAnim"] is { } name ? _host.ReadAnimation( name )?.Tracks.FirstOrDefault( x => x.Bone == "tag_torso" ) : null;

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

	public static Dictionary<string, GunKind> ReadAll( GameMount host )
	{
		var all = new Dictionary<string, GunKind>( StringComparer.OrdinalIgnoreCase );
		foreach ( var file in host.FilesIn( Root ).Order( StringComparer.OrdinalIgnoreCase ).ToArray() )
		{
			var weapon = new WeaponFile( file[Root.Length..].ToLowerInvariant(), host.ReadFile( file ) );
			if ( weapon.Class != Turret && weapon.ViewModel is not null && weapon.WorldModel is not null ) all[weapon.Name] = new( host, weapon );
		}
		foreach ( var gun in all.Values.Where( x => x.Weapon.AltWeapon is not null ) ) gun.Other = all.GetValueOrDefault( gun.Weapon.AltWeapon );
		foreach ( var gun in all.Values ) gun.IsOther = gun.Other is not null && gun.Id is var id && (id.Contains( "_semi" ) || id.Contains( "_slow" ));
		return all;
	}

	public void Register( MountContext context )
	{
		_rig = new( _host, $"weapons/{Id}", () => Build( _host ).Bones, Offsets );
		_rig.Register( context, Clips.Values.Select( x => x.Name ).Distinct() );
		context.Add( ResourceType.Model, $"weapons/{Id}/view", new AssemblyLoader( Build, false ) );
		var clips = Clips.Values.Select( x => x.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).Select( x => (x, _rig.ClipPath( x )) ).ToArray();
		context.Add( ResourceType.AnimationGraph, $"weapons/{Id}/view", new ClipGraph( _rig.SkeletonPath, clips, x => 0.05f, () => _ = _rig.Bones ) );
	}

	public async Task<(Model, Sandbox.Animation.Graph)> LoadViewAsync()
	{
		var model = await PreparedModel.LoadAsync( ViewModelPath );
		return (model, await ClipGraph.LoadPreparedAsync( GraphPath ));
	}

	public Task<Model> LoadWorldAsync() => PreparedModel.LoadAsync( WorldModelPath );
}

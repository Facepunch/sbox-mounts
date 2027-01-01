namespace IdTech3.jedi;

internal sealed class JediAmmoLoader( string name ) : ResourceLoader<JediAcademyMount>
{
	protected override object Load() => new BaseAmmoResource { Title = "Jedi Academy " + name, MaxReserve = JediWeapons.AmmoLimit( name ) };
}

internal sealed class JediWeaponLoader( JediWeaponDefinition definition, string title = null, JediSaberColor color = JediSaberColor.Blue, string hilt = "Kyle", string modelOverride = null ) : ResourceLoader<JediMount>
{
	private PrefabFile prefab;
	protected override async Task<object> LoadAsync()
	{
		var academy = Host as JediAcademyMount ?? await Sandbox.Mounting.Directory.Mount( "jediacademy" ) as JediAcademyMount;
		if ( academy?.IsMounted != true )
			return null;

		string name = title ?? definition.Title;
		string group = Host is JediOutcastMount ? "Jedi Outcast" : "Jedi Academy";
		string modelPath = modelOverride != null ? $"mount://{Host.Ident}/{modelOverride}.vmdl"
			: definition.Id == JediWeaponId.Saber ? $"mount://{academy.Ident}/{JediSaberDefinition.Load( academy, hilt ).Model}.vmdl"
			: definition.ModelPath;
		var model = Model.Load( modelPath );
		if ( model == null || model.IsError )
			return null;
		string category = definition.Id switch
		{
			JediWeaponId.Saber => "Lightsabers",
			JediWeaponId.Thermal or JediWeaponId.TripMine or JediWeaponId.DetPack or JediWeaponId.RocketLauncher => "Explosives",
			JediWeaponId.StunBaton => "Melee",
			_ => "Blasters"
		};
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", name )
			.WithMetadata( "Group", group ).WithMetadata( "Category", $"Weapon/{group}/{category}" )
			.WithMetadata( "PreviewModel", modelPath );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, name );
			root.NetworkMode = NetworkMode.Object;
			root.Tags.Add( "removable", "weapon" );
			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			var weapon = CreateWeapon( root, definition.Id );
			weapon.ModelOverridePath = modelOverride != null ? modelPath : null;
			weapon.Configure();
			weapon.DisplayName = name;
			if ( weapon is JediSaberWeapon saber )
			{
				saber.Hilt = hilt;
				saber.BladeColor = color;
			}
			var collider = root.AddComponent<BoxCollider>();
			collider.Center = renderer.Model.Bounds.Center;
			collider.Scale = renderer.Model.Bounds.Size;
			root.AddComponent<Rigidbody>();
		}
		return prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( prefab );
		prefab = null;
		base.Shutdown();
	}

	private static JediWeapon CreateWeapon( GameObject root, JediWeaponId id ) => id switch
	{
		JediWeaponId.StunBaton => root.AddComponent<JediStunBatonWeapon>(),
		JediWeaponId.BlasterPistol => root.AddComponent<JediBlasterPistolWeapon>(),
		JediWeaponId.Blaster => root.AddComponent<JediBlasterWeapon>(),
		JediWeaponId.Disruptor => root.AddComponent<JediDisruptorWeapon>(),
		JediWeaponId.Bowcaster => root.AddComponent<JediBowcasterWeapon>(),
		JediWeaponId.Repeater => root.AddComponent<JediRepeaterWeapon>(),
		JediWeaponId.Demp2 => root.AddComponent<JediDemp2Weapon>(),
		JediWeaponId.Flechette => root.AddComponent<JediFlechetteWeapon>(),
		JediWeaponId.RocketLauncher => root.AddComponent<JediRocketLauncherWeapon>(),
		JediWeaponId.Thermal => root.AddComponent<JediThermalWeapon>(),
		JediWeaponId.TripMine => root.AddComponent<JediTripMineWeapon>(),
		JediWeaponId.DetPack => root.AddComponent<JediDetPackWeapon>(),
		JediWeaponId.Concussion => root.AddComponent<JediConcussionWeapon>(),
		JediWeaponId.Bryar => root.AddComponent<JediBryarWeapon>(),
		JediWeaponId.Saber => root.AddComponent<JediSaberWeapon>(),
		_ => throw new ArgumentOutOfRangeException( nameof( id ), id, "Unknown Jedi Academy weapon." )
	};
}

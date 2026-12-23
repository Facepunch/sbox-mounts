namespace BlackOps2;

/// <summary>Something from the spawn menu that isn't a gun: a perk, grenades or a knife.</summary>
/// <param name="Item">The game's name for it.</param>
sealed record SupplyKind( string Id, string Title, string Item )
{
	public Perk Perk { get; init; }
	public Throwable? Grenade { get; init; }
	public Blade? Blade { get; init; }

	public static IEnumerable<SupplyKind> All =>
	[
		new( "frag", "Frag Grenades", Throwables.NameOf( Throwable.Frag ) ) { Grenade = Throwable.Frag },
		new( "semtex", "Semtex", Throwables.NameOf( Throwable.Semtex ) ) { Grenade = Throwable.Semtex },
		new( "monkey_bomb", "Monkey Bombs", Throwables.NameOf( Throwable.Monkey ) ) { Grenade = Throwable.Monkey },
		new( "claymore", "Claymores", Throwables.NameOf( Throwable.Claymore ) ) { Grenade = Throwable.Claymore },
		new( "knife", "Knife", ZombiesMode.NameOf( BlackOps2.Blade.Knife ) ) { Blade = BlackOps2.Blade.Knife },
		new( "bowie_knife", "Bowie Knife", ZombiesMode.NameOf( BlackOps2.Blade.Bowie ) ) { Blade = BlackOps2.Blade.Bowie },
		new( "galvaknuckles", "Galvaknuckles", ZombiesMode.NameOf( BlackOps2.Blade.Knuckles ) ) { Blade = BlackOps2.Blade.Knuckles },
		.. MachineKind.All.Where( x => x.Perk != Perk.None ).Select( x => new SupplyKind( x.Id, x.Title, ZombiesMode.BottleOf( x.Perk ) ) { Perk = x.Perk } )
	];

	public static SupplyKind Find( string id ) => All.FirstOrDefault( x => x.Id == id );

	/// <summary>How it lies around, or null when the installation doesn't have it.</summary>
	public string ModelIn( GameMount game )
	{
		if ( game.GetBlade( Item ) is not { } kind ) return null;
		if ( Grenade is { } what ) return game.FindModel( Throwables.ModelOf( what ) );
		return Blade switch
		{
			BlackOps2.Blade.Bowie => game.FindModel( "world_knife_bowie" ),
			BlackOps2.Blade.Knuckles => game.FindModel( "t6_wpn_taser_knuckles_world" ),
			_ => game.FindModel( kind.Weapon.WorldModel ) ?? game.FindModel( kind.Weapon.ViewModel )
		};
	}
}

/// <summary>
/// Gives what it is to whoever picks it up, and is gone. It counts as a weapon, as Sandbox puts those straight into the
/// hands of players who click on them.
/// </summary>
[Title( "Black Ops II Supply" ), Category( "Black Ops II" ), Icon( "local_drink" )]
public sealed class Supply : BaseCombatWeapon
{
	const float LeastSize = 5;

	[Property] public string KindId { get; set; }
	[Property] public ModelRenderer Shape { get; set; }
	[Property] public BoxCollider Box { get; set; }
	[Property] public Rigidbody Body { get; set; }

	internal SupplyKind Kind => SupplyKind.Find( KindId );

	protected override async Task OnLoad()
	{
		await base.OnLoad();
		// Players who join have to mount the game themselves
		if ( await Sandbox.Mounting.Directory.Mount( GameMount.Id ) is not GameMount game || !this.IsValid() || Kind?.ModelIn( game ) is not { } path ) return;
		_ = Show( path );
	}

	async Task Show( string path )
	{
		var model = await ModelLoader.LoadPreparedAsync( path );
		if ( !this.IsValid() || !Shape.IsValid() || !model.IsValid() || model.IsError ) return;
		Shape.Model = model;
		Shape.Enabled = true;
		// It would fall through the floor before
		Box.Center = model.Bounds.Center;
		Box.Scale = Vector3.Max( model.Bounds.Size, LeastSize );
		Box.Enabled = true;
		Body.Enabled = true;
	}

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Kind is { } kind && inventory.GetComponentInParent<PlayerController>() is { } player && ZombiesMode.Current?.Receive( player, kind ) == true ) GameObject.Destroy();
		return false;
	}

	public override bool CanPrimaryAttack() => false;
	public override bool CanSecondaryAttack() => false;
	public override bool CanReload() => false;
}

/// <summary>Puts a supply in the spawn menu.</summary>
sealed class SupplyPrefab( SupplyKind kind, string model ) : ResourceLoader<BaseGameMount>
{
	PrefabFile _prefab;

	// The model isn't loaded here, as that would hold up the game
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", model );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, kind.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );
			var supply = root.AddComponent<Supply>();
			supply.KindId = kind.Id;
			supply.DisplayName = kind.Title;
			supply.UsesAmmo = supply.UsesClips = false;
			supply.Shape = new GameObject( root, true, "Model" ).AddComponent<ModelRenderer>( false );
			supply.Box = root.AddComponent<BoxCollider>( false );
			supply.Body = root.AddComponent<Rigidbody>( false );
		}
		return _prefab = builder.Create();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}

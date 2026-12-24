namespace BlackOps2;

/// <summary>A perk machine, the Pack-a-Punch, a mystery box or a gun on the wall. Free of charge, unless there's a round going on.</summary>
[Title( "Black Ops II Machine" ), Category( "Black Ops II" ), Icon( "local_drink" )]
public sealed partial class Machine : Component, Component.IPressable, IShop
{
	/// <summary>How far away someone can be, from the machine's middle to their feet.</summary>
	const float Reach = 160;
	const string Post = "models/dev/box.vmdl";

	[Property] public string KindId { get; set; }
	[Property] public ModelRenderer Renderer { get; set; }
	[Property] public ModelCollider Collider { get; set; }
	/// <summary>There was no wall, so it's on a post.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool Stands { get; set; }

	/// <summary>The wall behind it has a board already, or the paint of one.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool IsBare { get; set; }

	internal MachineKind Kind => MachineKind.Find( KindId );
	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	MysteryBox Box => GetComponent<MysteryBox>();

	protected override async Task OnLoad()
	{
		await base.OnLoad();
		// Players who join have to mount the game themselves
		await Sandbox.Mounting.Directory.Mount( GameMount.Id );
		if ( !this.IsValid() || Kind is not { } kind || Mount is not { } mount ) return;
		if ( kind.Models.Select( mount.FindModel ).FirstOrDefault( x => x is not null ) is { } path )
		{
			_lit = path;
			_ = Show( IsDark ? DarkPath : path );
		}
		if ( kind.Hangs ) _ = Hang( kind, mount );
	}

	async Task Show( string path )
	{
		var model = await ModelLoader.LoadPreparedAsync( path );
		if ( !this.IsValid() || !Renderer.IsValid() || !model.IsValid() || model.IsError ) return;
		Renderer.Model = model;
		Renderer.Enabled = !IsBare;
		if ( !Collider.IsValid() ) return;
		Collider.Model = model;
		Collider.Enabled = true;
	}

	/// <summary>Put what it sells on its board.</summary>
	async Task Hang( MachineKind kind, GameMount mount )
	{
		var model = kind.Gun is not null ? await (mount.GetGun( kind.Gun )?.LoadWorldAsync() ?? Task.FromResult<Model>( null ))
			: await ModelLoader.LoadPreparedAsync( mount.FindModel( kind.Grenade is { } what ? Throwables.ModelOf( what ) : kind.Blade == Blade.Bowie ? "world_knife_bowie" : "t6_wpn_taser_knuckles_world" ) );
		if ( !this.IsValid() || !model.IsValid() || model.IsError ) return;
		var ware = Child( "Ware" );
		// Grenades would be hard to make out
		float size = kind.Grenade switch { null => 1, Throwable.Claymore => IsBare ? 1 : MineScale, _ => GrenadeScale };
		// This one is turned to whoever buys it
		if ( kind.Grenade is Throwable.Claymore ) ware.LocalRotation = Rotation.FromYaw( 90 );
		var bounds = model.Bounds.Rotate( ware.LocalRotation );
		ware.LocalScale = size;
		ware.LocalPosition = IsBare ? Vector3.Zero : new Vector3( -bounds.Center.x * size, WareFront - bounds.Mins.y * size, -bounds.Center.z * size );
		ware.AddComponent<ModelRenderer>().Model = model;
	}

	protected override void OnStart()
	{
		if ( !Stands ) return;
		var post = Child( "Post" );
		post.LocalPosition = new Vector3( 0, -4, -24 );
		var wood = post.AddComponent<ModelRenderer>();
		wood.Model = Model.Load( Post );
		wood.Tint = new Color( 0.17f, 0.12f, 0.08f );
		post.LocalScale = new Vector3( 4, 4, 56 ) / wood.Model.Bounds.Size;
	}

	const float WareFront = 4.5f, GrenadeScale = 2.5f, MineScale = 2;

	GameObject Child( string name )
	{
		var child = new GameObject( GameObject, true, name );
		child.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		return child;
	}

	static PlayerController Who( IPressable.Event e ) => e.Source.IsValid() ? e.Source.GetComponentInParent<PlayerController>() : null;

	public bool CanPress( IPressable.Event e ) => Who( e ) is { } player && Kind is not null && !Falls && Box?.IsFor( player ) != false;

	public bool Press( IPressable.Event e )
	{
		if ( Who( e ) is not { } player ) return false;
		Use( player );
		return true;
	}

	public IPressable.Tooltip? GetTooltip( IPressable.Event e )
	{
		if ( Kind is not { } kind || Who( e ) is not { } player || Offer( player ) is not { } offer ) return null;
		return new IPressable.Tooltip( offer.Cost > 0 ? $"{offer.Title} [{offer.Cost}]" : offer.Title, kind.Upgrades ? "upgrade" : kind.Surprises ? "help_center" : kind.Hangs ? "sell" : "local_drink", offer.Problem ?? kind.Offer, offer.Problem is null, this );
	}

	IEnumerable<Vector3> IShop.Counters => [WorldPosition];
	void IShop.Buy( PlayerController player ) => Use( player );
	(string, int, string)? IShop.Offer( PlayerController player ) => Offer( player );

	internal (string Title, int Cost, string Problem)? Offer( PlayerController player )
	{
		if ( Falls || Kind is not { } kind || ZombiesMode.Current is not { } mode || ZombiesMode.IsDown( player ) || ZombiesMode.IsDrinking( player ) ) return null;
		if ( Box is { } box )
		{
			if ( !box.IsFor( player ) ) return null;
			if ( box.State == BoxState.Offering ) return (box.Offered ?? "the gun", 0, null);
		}
		return (mode.HasGunOf( player, kind ) ? $"{kind.Title} ammo" : kind.Title, mode.CostFor( player, kind ), mode.WhyNot( player, kind, WorldPosition ));
	}

	[Rpc.Host]
	void Use( PlayerController player )
	{
		if ( !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( Falls || Kind is not { } kind || ZombiesMode.IsDown( player ) || ZombiesMode.IsDrinking( player ) || player.WorldPosition.Distance( WorldPosition ) > Reach ) return;
		if ( IsDark )
		{
			Hear( "evt_perk_deny" );
			return;
		}
		if ( Box is { } box )
		{
			bool takes = box.State == BoxState.Offering;
			if ( !box.Use( player ) ) Hear( "evt_perk_deny" );
			else if ( !takes ) Hear( "zmb_cha_ching" );
			return;
		}
		bool sold = ZombiesMode.Current?.Buy( player, kind, WorldPosition ) == true;
		if ( sold ) Hear( "zmb_cha_ching" );
		if ( kind.Hangs && sold ) Hear( "zmb_weap_wall" );
		else Hear( sold ? kind.Sting : "evt_perk_deny" );
		if ( sold && kind.Perk != Perk.None ) Hear( "evt_bottle_dispense" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Hear( string sound ) => Mount?.Sounds?.Play( sound, GameObject, Kind is { Hangs: true } ? Vector3.Zero : Vector3.Up * 50 );
}

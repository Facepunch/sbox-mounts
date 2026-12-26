namespace BlackOps2;

/// <summary>Puts a machine in the spawn menu.</summary>
sealed class MachinePrefab( MachineKind kind, string model ) : ResourceLoader<GameMount>
{
	PrefabFile _prefab;

	public static string PathOf( MachineKind kind ) => $"entities/machines/{kind.Id}.prefab";

	public static void Register( MountContext context, GameMount host )
	{
		foreach ( var kind in MachineKind.All )
		{
			if ( kind.Models.Select( host.FindModel ).FirstOrDefault( x => x is not null ) is not { } model || kind.Gun is not null && host.GetGun( kind.Gun ) is null ) continue;
			if ( kind.Gun is not null ) model = host.GetGun( kind.Gun ).WorldModelPath;
			else if ( kind.Grenade is { } what ) model = host.FindModel( Throwables.ModelOf( what ) ) ?? model;
			else if ( kind.Blade == Blade.Bowie ) model = host.FindModel( "world_knife_bowie" ) ?? model;
			var loader = new MachinePrefab( kind, model );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, PathOf( kind ), loader );
		}
	}

	// The model isn't loaded here, as that would hold up the game: machines load their own when they spawn
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", kind.Title ).WithMetadata( "Group", Host.Title ).WithMetadata( "PreviewModel", model );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, kind.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable" );
			var machine = root.AddComponent<Machine>();
			machine.KindId = kind.Id;
			// Hidden until it has a model, as empty renderers show a white box
			machine.Renderer = kind.Surprises ? root.AddComponent<SkinnedModelRenderer>( false ) : root.AddComponent<ModelRenderer>( false );
			machine.Collider = root.AddComponent<ModelCollider>( false );
			if ( kind.Surprises ) root.AddComponent<MysteryBox>();
			// Stays put, but the physics gun can move it
			root.AddComponent<Rigidbody>().MotionEnabled = false;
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

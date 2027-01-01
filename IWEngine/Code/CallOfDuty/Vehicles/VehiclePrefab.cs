namespace IWEngine.CallOfDuty;

/// <summary>Puts a vehicle in the spawn menu.</summary>
sealed class VehiclePrefab( VehicleKind kind, string model ) : ResourceLoader<BaseGameMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", model == kind.Model ? kind.Title : $"{kind.Title} (Winter)" ).WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.FindModel( model ) );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, kind.Title ) { NetworkMode = NetworkMode.Object };
			root.Tags.Add( "removable", Vehicle.Tag );
			var collider = root.AddComponent<ModelCollider>();
			collider.Model = Model.Load( VehicleShape.FullPathOf( kind.Id ) );
			var body = root.AddComponent<Rigidbody>();
			body.EnableImpactDamage = false;
			body.CollisionEventsEnabled = true;
			var vehicle = root.AddComponent<Vehicle>();
			vehicle.KindName = kind.Id;
			vehicle.ModelName = model;
			vehicle.Body = body;
			// Hidden until it has a model, as empty renderers show a white box
			vehicle.Renderer = new GameObject( root, true, "Model" ).AddComponent<SkinnedModelRenderer>( false );
			var rig = Sandbox.Mounting.Directory.Get( GameMount.Id ) is GameMount mount ? kind.RigOf( mount, model ) : null;
			VehicleGun gun( string name, Formats.WeaponFile weapon )
			{
				if ( weapon is null ) return null;
				var made = new GameObject( root, true, name ).AddComponent<VehicleGun>();
				made.GunName = weapon.Name;
				return made;
			}
			(vehicle.MainGun, vehicle.SideGun, vehicle.TopGun) = (gun( "Main Gun", kind.MainGun ), gun( "Machine Gun", kind.SideGun ), gun( "Top Gun", kind.TopGun ));
			// The way out on top comes last
			float side = kind.IsTank ? 92 : kind.IsFixed ? 80 : 68, top = (rig?.PlaceOf( "tag_turret" ).z ?? 60) + 48;
			vehicle.Exits = new[] { new Vector3( 0, side, 6 ), new Vector3( 0, -side, 6 ), new Vector3( -kind.File.Back - 30, 0, 6 ), new Vector3( kind.File.Front + 35, 0, 6 ), new Vector3( 0, 0, top ) }.Select( ( x, i ) => new GameObject( root, true, $"Exit {i + 1}" ) { LocalPosition = x } ).ToArray();
			var chairs = new List<VehicleSeat>();
			for ( int i = 0; i < kind.Seats.Length; i++ )
			{
				var place = new GameObject( root, true, $"{kind.Seats[i].Kind} Seat" );
				if ( rig is not null ) place.LocalPosition = rig.PlaceOf( kind.Seats[i].Bone ) + Vector3.Down * kind.DropOf( kind.Seats[i].Kind, rig );
				var seat = place.AddComponent<VehicleSeat>();
				seat.Number = i;
				bool stands = kind.Seats[i].Kind == SeatKind.Gunner || kind.IsFixed;
				// Sandbox's avatars have their feet where the game's soldiers have their seat
				seat.SeatPosition = new GameObject( place, true, "Avatar" ) { LocalPosition = kind.IsFixed && !kind.IsMounted ? Vector3.Zero : stands ? Vector3.Backward * VehicleSeat.AvatarBack : Vector3.Down * VehicleSeat.AvatarSeat };
				seat.SitPose = stands ? BaseChair.AnimatorSitPose.Standing : BaseChair.AnimatorSitPose.Chair;
				seat.AllowWeapons = false;
				seat.TooltipTitle = "";
				seat.ExitPoints = vehicle.Exits;
				chairs.Add( seat );
			}
			vehicle.Seats = chairs.ToArray();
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

namespace Descent;

internal sealed class PyroLoader( int id, string title ) : ResourceLoader<GameMount>
{
	PrefabFile _prefab;
	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			var sphere = go.AddComponent<SphereCollider>();
			if ( id < 0 )
			{
				var index = Host.Pig.Ship.Model;
				var path = $"mount://descent/models/model_{index:00}.vmdl";
				var hull = go.AddComponent<ModelRenderer>();
				hull.Model = Model.Load( path );
				if ( hull.Model is not { IsError: false } ) throw new InvalidDataException( path );
				builder.WithMetadata( "PreviewModel", path );
				float radius = sphere.Radius = Host.Pig.Models[index].Radius * PolyModelLoader.UnitScale;
				var ship = go.AddComponent<PyroGX>();
				ship.SeatPosition = new GameObject( go, true, "Pilot" );
				ship.EyePosition = new GameObject( go, true, "Cockpit" );
				ship.AllowWeapons = false;
				ship.TooltipTitle = title;
				ship.ExitPoints = new GameObject[4];
				for ( int i = 0; i < 4; i++ )
				{
					var exit = new GameObject( go, true, $"Exit {i}" );
					exit.LocalPosition = Rotation.FromYaw( 90 * i ) * Vector3.Left * (radius + 32);
					ship.ExitPoints[i] = exit;
				}
			}
			else
			{
				sphere.Radius = Host.Pig.Pickup( id ).Size * PolyModelLoader.UnitScale;
				sphere.IsTrigger = true;
				go.Tags.Add( "trigger" );
				go.AddComponent<PyroPickup>().Kind = id;
			}
			builder.WithMetadata( "Title", title );
		}
		return _prefab = builder.Create() ?? throw new InvalidDataException( title );
	}
	protected override void Shutdown()
	{
		if ( _prefab is not null ) PrefabBuilder.Destroy( _prefab );
		_prefab = null;
	}
}

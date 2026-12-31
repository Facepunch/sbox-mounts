namespace Descent;

// Names and range flags from the 24 staged npc_vj_descent_robot_XX/shared.lua files.
internal sealed class RobotLoader( int index ) : ResourceLoader<GameMount>
{
	PrefabFile _prefab;
	internal static (string Name, bool Ranged) Settings( int id ) => id switch
	{
		00 => ("Medium Hulk", true),
		01 => ("Medium Lifter", false),
		02 => ("Spider Processing Robot", true),
		03 => ("Class 1 Drone", true),
		04 => ("Class 2 Drone", true),
		05 => ("Cloaked Class 1 Driller", true),
		06 => ("Unknown Silver Robot", true),
		07 => ("Class 2 Supervisor Robot", false),
		08 => ("Secondary Lifter", true),
		09 => ("Class 1 Heavy Driller", true),
		10 => ("Class 3 Gopher Robot", true),
		11 => ("Class 1 Platform Robot", true),
		12 => ("Class 2 Platform Robot", true),
		13 => ("Split Pod (Red Triangle)", false),
		14 => ("Baby Spider", true),
		15 => ("Fusion Hulk", true),
		16 => ("Super Hulk", true),
		17 => ("Boss 1", true),
		18 => ("Cloaked Lifter", false),
		19 => ("Class 1 Driller", true),
		20 => ("Small Hulk", true),
		21 => ("Advanced Lifter", false),
		22 => ("PTMC Defense Prototype", true),
		23 => ("Boss 2 (SCREAM)", true),
		_ => throw new InvalidDataException( "Unknown robot" )
	};

	protected override object Load()
	{
		var (title, ranged) = Settings( index );
		var info = Host.Pig.Robots[index];
		var model = Host.Pig.Models[info.ModelNumber];
		BBox silhouette = default;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var go = new GameObject( true, title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "descent_robot" );
			var box = go.AddComponent<BoxCollider>();
			var bounds = PolyModelLoader.Bounds( model );
			box.Center = bounds.Center;
			box.Scale = bounds.Size;
			// Only listen to the engine stimulus bus. Lua handles target acquisition.
			var senses = go.AddComponent<Sandbox.Npcs.Layers.SensesLayer>();
			senses.Targets = 0;
			senses.SightRange = senses.HearingRange = 0;
			var robot = go.AddComponent<DescentRobot>();
			robot.RobotIndex = index;
			robot.HasRangeAttack = ranged;
			robot.Health = robot.MaxHealth = System.MathF.Max( info.Strength, 1 );
			for ( int part = 0; part < model.SubmodelCount; part++ )
			{
				var node = new GameObject( go, true, $"submodel_{part}" );
				var renderer = node.AddComponent<ModelRenderer>();
				renderer.Model = Model.Load( $"mount://descent/parts/{info.ModelNumber}_{part}.vmdl" );
				if ( renderer.Model is not { IsError: false } ) throw new InvalidDataException( node.Name );
				node.LocalPosition = DescentRobot.RestOffset( model, part );
				var mesh = renderer.Model.Bounds;
				var min = mesh.Mins + node.LocalPosition;
				var max = mesh.Maxs + node.LocalPosition;
				silhouette = part == 0 ? new BBox( min, max ) : silhouette.AddPoint( min ).AddPoint( max );
			}
			// PIG forward maps to +X. Only the spawn menu looks back along -X.
			var view = new GameObject( go, true, "Thumbnail" ) { LocalRotation = Rotation.FromYaw( 180 ) };
			var camera = view.AddComponent<ThumbnailCamera>();
			// Use all rest-pose meshes, including arms beyond the collision hull.
			camera.FitToBounds = false;
			camera.FieldOfView = 8;
			float extent = System.MathF.Max( silhouette.Size.y, silhouette.Size.z ) * 0.54f;
			float distance = extent / System.MathF.Tan( camera.FieldOfView * System.MathF.PI / 360 );
			view.LocalPosition = new Vector3( silhouette.Maxs.x + distance, silhouette.Center.y, silhouette.Center.z );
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

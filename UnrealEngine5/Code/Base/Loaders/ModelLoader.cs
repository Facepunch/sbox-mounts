namespace UnrealEngine5;

internal sealed class ModelLoader( Package package, bool skeletal, string asset, int skeletonTag ) : ResourceLoader<GameMount>
{
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		type = ResourceType.AnimationGraph;
		return skeletonTag >= 0 && name.EndsWith( ".ag", StringComparison.OrdinalIgnoreCase ) &&
			Host.ClipForSkeleton( skeletonTag, name[..^3] ) is { } clip
			? new LoopGraphLoader( clip ) : null;
	}

	protected override object Load()
	{
		var source = new PackageData( Host.Pak, package, asset );
		var data = new MeshData( source, skeletal );
		var builder = Model.Builder.WithName( Path );
		var materials = new Material[data.Materials.Length];
		Material fallback = null;

		Material ResolveMaterial( int index )
		{
			if ( (uint)index < materials.Length && data.Materials[index] is { } path )
			{
				var material = materials[index] ??= Material.Load( Host.MaterialPath( path ) );
				if ( material is { IsError: false } ) return material;
			}

			return fallback ??= Material.Load( Host.MaterialPath( "/Engine/EngineMaterials/DefaultMaterial" ) ) is { IsError: false } shared
				? shared : Material.Load( "materials/default/white.vmat" );
		}

		int level = 0;
		foreach ( var lod in data.Levels )
		{
			if ( level > 0 && lod.SwitchDistance == 0 ) continue;
			builder.WithLodDistance( level, lod.SwitchDistance );
			foreach ( var section in lod.Sections )
			{
				if ( section.Triangles == 0 ) continue;
				var mesh = Geometry.Create( lod, section, data.Bones, ResolveMaterial( section.Material ) );
				builder.AddMesh( mesh, level );
			}
			level++;
		}

		foreach ( var bone in data.Bones )
			builder.AddBone( bone.Name, bone.Pose.Position, bone.Pose.Rotation, bone.Bounds, bone.Parent < 0 ? null : data.Bones[bone.Parent].Name );

		// A mesh socket overrides the shared skeleton's socket of the same name.
		var bones = skeletal ? data.Bones.ToDictionary( b => b.Name, StringComparer.OrdinalIgnoreCase ) : null;
		HashSet<string> sockets = skeletal ? new( StringComparer.OrdinalIgnoreCase ) : null;
		foreach ( int socket in data.Sockets )
			AddSocket( source, socket );

		if ( skeletal )
		{
			if ( Host.Dependency( data.Skeleton ) is { } skeleton )
			{
				for ( int i = 1; i <= skeleton.ExportCount; i++ )
					if ( skeleton.Class( i ) == "SkeletalMeshSocket" ) AddSocket( skeleton, i );
			}
			Physics.AddRagdoll( Host, builder, Host.Dependency( data.Physics ), bones );
		}
		else Physics.AddCollision( Host, builder, source, data );
		return builder.Create();

		void AddSocket( PackageData package, int index )
		{
			var r = package.Open( index );
			string name = null, bone = null;
			var position = Vector3.Zero;
			var rotation = Rotation.Identity;
			foreach ( int field in r.Properties() )
			{
				switch ( field )
				{
					case 0: name = package.Name( r ); break;
					case 1 when skeletal: bone = package.Name( r ); break;
					default:
						if ( field == (skeletal ? 2 : 1) ) position = r.Position3();
						else if ( field == (skeletal ? 3 : 2) ) rotation = r.Rotator();
						else if ( field == (skeletal ? 4 : 3) ) r.Take( 24 );
						break;
				}
			}
			if ( name is null || sockets?.Add( name ) == false ) return;
			if ( bone is not null )
			{
				if ( !bones.TryGetValue( bone, out var parent ) ) return;
				bone = parent.Name;
				position *= parent.Pose.Scale;
			}
			builder.AddAttachment( name, position, rotation, bone );
		}
	}
}

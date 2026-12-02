using IdTech3.Formats;
using Sandbox.Animation;

namespace IdTech3;

/// <summary>ET animation banks share one skeleton between the named sequences in their .aninc tables.</summary>
internal sealed class MdxBank
{
	readonly GameData game;
	readonly string path;
	readonly Lazy<byte[]> _data;
	readonly Lazy<Mds.BoneXform[]> _bindPose;
	readonly Lazy<ModelBone[]> _bindBones;
	internal Mds.BoneXform[] BindPose => _bindPose.Value;
	internal ModelBone[] BindBones => _bindBones.Value;

	internal MdxBank( GameData game, string path )
	{
		this.game = game;
		this.path = path;
		_data = new( () => game.Read( path ) );
		_bindPose = new( () => Pose( 0 ) );
		_bindBones = new( () => BoneInfo().Select( (bone, i) =>
		{
			var bind = World( BindPose[i] );
			return new ModelBone { Name = bone.Name, Parent = bone.Parent, Position = bind.Position,
				Qx = bind.Rotation.x, Qy = bind.Rotation.y, Qz = bind.Rotation.z, Qw = bind.Rotation.w };
		} ).ToArray() );
	}

	internal const string Body = "animations/human/base/body.mdx";

	internal Mds.BoneXform[] Pose( int frame ) => Mdm.ReadPose( _data.Value, frame );
	internal int Frames => new Bin( _data.Value ).I32( 72 );

	internal (string Name, int Parent)[] BoneInfo()
	{
		var data = new Bin( _data.Value );
		var result = new (string, int)[data.I32( 76 )];
		for ( int i = 0; i < result.Length; i++ )
		{
			int offset = data.I32( 84 ) + 80 * i;
			result[i] = (data.Str( offset, 64 ), data.I32( offset + 64 ));
		}
		return result;
	}

	internal static Transform World( Mds.BoneXform bone ) =>
		new( bone.Translation, Convert3.R( bone.Axis ).Inverse );

	internal static Transform Local( Mds.BoneXform[] pose, int bone, int parent ) =>
		parent < 0 ? World( pose[bone] ) : World( pose[parent] ).ToLocal( World( pose[bone] ) );

	internal void Register( MountContext context )
	{
		var full = $"{game.Dir}/{path}";
		context.Add( ResourceType.AnimationSkeleton, full, new SkeletonLoader( this ) );
		var table = game.Fs.ReadText( PathUtil.StripExtension( path ) + ".aninc" );
		if ( table is null ) return;
		var names = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		foreach ( var line in table.Split( '\n' ) )
		{
			var fields = line.Split( "//", 2 )[0].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( fields.Length < 8 || !int.TryParse( fields[1], out int first ) || !int.TryParse( fields[2], out int count ) ) continue;
			float fps = Num.F( fields[4] );
			if ( first < 0 || count <= 0 || fps <= 0 || !names.Add( fields[0] ) ) continue;
			context.Add( ResourceType.AnimationClip, $"{full}/{fields[0]}", new SequenceLoader( this, first, count, fps, fields[7] == "1", game.ResourcePath( path, ".skel" ) ) );
		}
	}

	sealed class SkeletonLoader( MdxBank bank ) : ResourceLoader<IdTech3Mount>
	{
		protected override object Load()
		{
			var pose = bank.Pose( 0 );
			if ( pose is null ) return null;
			var info = bank.BoneInfo();
			var builder = Skeleton.Builder;
			for ( int i = 0; i < info.Length; i++ )
			{
				int parent = info[i].Parent;
				builder.AddBone( info[i].Name, Local( pose, i, parent ), parent < 0 ? null : info[parent].Name );
			}
			return builder.Create( Path );
		}
	}

	sealed class SequenceLoader( MdxBank bank, int first, int count, float fps, bool reversed, string skeletonPath ) : ResourceLoader<IdTech3Mount>
	{
		protected override object Load()
		{
			if ( first > bank.Frames - count ) return null;
			var skeleton = Skeleton.Load( skeletonPath );
			if ( !skeleton.IsValid() ) return null;
			var info = bank.BoneInfo();
			var order = skeleton.Bones.Select( b => Array.FindIndex( info, item => item.Name == b.Name ) ).ToArray();
			if ( order.Contains( -1 ) ) return null;
			var builder = Clip.Builder;
			builder.FrameRate = fps;
			builder.Skeleton = skeleton;
			var locals = new Transform[order.Length];
			for ( int f = 0; f < count; f++ )
			{
				var pose = bank.Pose( first + (reversed ? count - 1 - f : f) );
				if ( pose is null ) return null;
				for ( int i = 0; i < order.Length; i++ )
					locals[i] = Local( pose, order[i], info[order[i]].Parent );
				builder.AddFrame( locals );
			}
			return builder.Create( Path );
		}
	}
}

using Marathon.Formats;

namespace Marathon.Game;

/// <summary>
/// Poses a gun on its own skeleton with the game's clips for it (bolt, magazine, belt) and
/// carries its attachments along on the bones they mount to. Left alone it holds the gun's idle
/// pose, which is what lays a machine gun's belt in place; a view model drives it instead.
/// </summary>
[Title( "Marathon Gun Rig" ), Category( "Marathon" )]
public sealed class GunRig : Component
{
	const float Scale = 39.37f;

	/// <summary>Name of the weapon whose record to use.</summary>
	[Property] public string Weapon { get; set; }

	[Property] public SkinnedModelRenderer Renderer { get; set; }

	/// <summary>An attachment's object is named after the marker it mounts to.</summary>
	internal static string AttachmentName( uint socket ) => $"mount_{socket:x8}";

	/// <summary>Not drawn, for the scoped view.</summary>
	internal bool Hidden { get; set; }

	GunRecord record;
	TigerSkeleton skeleton;
	Dictionary<uint, GunMarkers.Marker> markers;
	readonly List<(GameObject Object, GunMarkers.Marker Marker)> mounted = new();
	Rotation[] localRot, modelRot;
	Vector3[] localPos, modelPos;
	float[] scale;
	Model boned;
	BoneCollection.Bone[] bones;
	bool loaded;
	uint clipTag;
	float clipFrame;

	bool Load()
	{
		if ( loaded ) return skeleton is not null;
		loaded = true;
		var mount = MarathonMount.Current;
		record = GunRecord.For( Weapon );
		if ( record is null || mount is null ) return false;
		skeleton = TigerSkeleton.Read( mount.ReadTag( record.Skeleton ) );
		if ( skeleton is null ) return false;
		markers = mount.Markers( record );
		int n = skeleton.Count;
		localRot = new Rotation[n]; modelRot = new Rotation[n];
		localPos = new Vector3[n]; modelPos = new Vector3[n];
		scale = new float[n];
		foreach ( var (socket, _) in record.Attachments )
		{
			var child = GameObject.Children.FirstOrDefault( c => c.Name == AttachmentName( socket ) );
			if ( child.IsValid() && markers.TryGetValue( socket, out var marker ) ) mounted.Add( (child, marker) );
		}
		clipTag = record.Gun.Idle;
		return true;
	}

	/// <summary>Holds a clip at a frame. 0 returns to the idle.</summary>
	internal void Hold( uint clip, float frame )
	{
		if ( !Load() ) return;
		clipTag = clip == 0 ? record.Gun.Idle : clip;
		clipFrame = clip == 0 ? 0 : frame;
		Apply();
	}

	protected override void OnUpdate()
	{
		if ( Load() ) Apply();
	}

	void Apply()
	{
		if ( !Renderer.IsValid() || Renderer.Model is null ) return;
		var clip = MarathonMount.Current?.Clip( clipTag );
		var slots = GunRigOrder.Slots( clip, skeleton.Count );
		bool absolute = clip?.IsAbsolute( skeleton, slots ) == true;

		for ( int i = 0; i < skeleton.Count; i++ )
		{
			localPos[i] = skeleton.LocalPosition[i];
			localRot[i] = skeleton.LocalRotation[i];
			int p = skeleton.Parent[i];
			int slot = slots[i];
			scale[i] = (p >= 0 && p < i ? scale[p] : 1f) * (clip?.ScaleAt( slot, clipFrame ) ?? 1f);
			if ( clip is null ) continue;
			if ( absolute || clip.IsWhole( slot ) )
			{
				if ( clip.HasPosition( slot ) ) localPos[i] = clip.PositionAt( slot, clipFrame );
				if ( clip.HasRotation( slot ) ) localRot[i] = clip.RotationAt( slot, clipFrame );
			}
			else
			{
				// The change is in the bone's own frame.
				localPos[i] += localRot[i] * clip.PositionAt( slot, clipFrame );
				localRot[i] *= clip.RotationAt( slot, clipFrame );
			}
		}
		skeleton.ToModel( localRot, localPos, modelRot, modelPos );

		if ( boned != Renderer.Model )
		{
			// Looking bones up by name every frame would make a name for each of them every time.
			boned = Renderer.Model;
			bones = Enumerable.Range( 0, skeleton.Count ).Select( i => boned.Bones.GetBone( BodyModelLoader.BoneName( skeleton, i ) ) ).ToArray();
		}
		for ( int i = 0; i < skeleton.Count; i++ )
		{
			if ( bones[i] is { } bone ) Renderer.SetBoneTransform( bone, new Transform( modelPos[i] * Scale, modelRot[i], MathF.Max( scale[i], 0.001f ) ) );
		}

		Renderer.RenderOptions.Game = !Hidden;
		foreach ( var (obj, marker) in mounted )
		{
			if ( !obj.IsValid() ) continue;
			obj.LocalTransform = Place( marker );
			bool visible = !Hidden && (marker.Bone >= scale.Length || scale[marker.Bone] > 0.05f);
			foreach ( var r in obj.Components.GetAll<ModelRenderer>( FindMode.EverythingInSelf ) )
				r.RenderOptions.Game = visible;
		}
	}

	Transform Place( GunMarkers.Marker m )
	{
		int b = Math.Clamp( m.Bone, 0, skeleton.Count - 1 );
		return new Transform( (modelPos[b] + modelRot[b] * m.Position) * Scale, modelRot[b] * m.Rotation );
	}

	/// <summary>A mounting point in the gun's space (inches), in the current pose.</summary>
	internal Transform? Marker( uint socket )
	{
		if ( !Load() || !markers.TryGetValue( socket, out var m ) ) return null;
		return Place( m );
	}

	/// <summary>A mounting point in the rest pose, for building prefabs.</summary>
	internal static Transform? RestMarker( TigerSkeleton skeleton, Dictionary<uint, GunMarkers.Marker> markers, uint socket )
	{
		if ( skeleton is null || !markers.TryGetValue( socket, out var m ) ) return null;
		int b = Math.Clamp( m.Bone, 0, skeleton.Count - 1 );
		return new Transform( (skeleton.ModelPosition[b] + skeleton.ModelRotation[b] * m.Position) * Scale, skeleton.ModelRotation[b] * m.Rotation );
	}
}

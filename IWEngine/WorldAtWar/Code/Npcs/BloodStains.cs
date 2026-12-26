namespace WorldAtWar;

/// <summary>
/// Blood that sticks to a body where it was hit, and stays on it when it falls. Every machine does this for itself.
/// </summary>
[Hide]
public sealed class BloodStains : Component
{
	/// <summary>On one body, and on all of them.</summary>
	const int Most = 10, MostAltogether = 160;
	/// <summary>Hits are on a rough shape around the body, so the picture has to reach a bit further.</summary>
	const float Depth = 14, Sink = 3;
	static string[] Bones => ["j_head", "j_neck", "j_spine4", "j_spinelower", "j_mainroot", "j_shoulder_le", "j_shoulder_ri", "j_elbow_le", "j_elbow_ri", "j_wrist_le", "j_wrist_ri",
		"j_hip_le", "j_hip_ri", "j_knee_le", "j_knee_ri", "j_ankle_le", "j_ankle_ri"];

	sealed record Stain( string Bone, Transform Place, Decal Decal );

	readonly List<Stain> _stains = [];
	SkinnedModelRenderer _body;

	static EffectPicture Picture => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Pictures?.Blood;

	/// <summary>Stain a body.</summary>
	/// <param name="into">Which way the blood was going.</param>
	/// <param name="size">How wide it is.</param>
	public static void Add( SkinnedModelRenderer body, Vector3 at, Vector3 into, float size )
	{
		if ( Application.IsDedicatedServer || !body.IsValid() || Picture is not { } picture ) return;
		(string Bone, Transform Place)? nearest = null;
		foreach ( var bone in Bones )
			if ( body.TryGetBoneTransform( bone, out var place ) && (nearest is null || place.Position.Distance( at ) < nearest.Value.Place.Position.Distance( at )) ) nearest = (bone, place);
		if ( nearest is not { } found ) return;
		var turned = Rotation.LookAt( into ) * Rotation.FromRoll( Game.Random.Float( 360 ) );
		On( body ).Put( found.Bone, found.Place.WithScale( 1 ).ToLocal( new Transform( at + into.Normal * Sink, turned ) ), picture, size );
	}

	static BloodStains On( SkinnedModelRenderer body )
	{
		if ( body.GetComponent<BloodStains>() is { } stains ) return stains;
		stains = body.AddComponent<BloodStains>();
		stains.Flags |= ComponentFlags.NotNetworked | ComponentFlags.NotSaved;
		stains._body = body;
		return stains;
	}

	void Put( string bone, Transform place, EffectPicture picture, float size )
	{
		if ( Scene.GetAllComponents<BloodStains>().Sum( x => x._stains.Count ) >= MostAltogether ) return;
		var stain = new GameObject( true, "Blood" );
		stain.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var decal = stain.AddComponent<Decal>();
		decal.Decals = picture.Stain;
		decal.Size = size;
		decal.Depth = Depth;
		_stains.Add( new( bone, place, decal ) );
		if ( _stains.Count > Most ) Remove( _stains[0] );
		Follow();
	}

	void Remove( Stain stain )
	{
		_stains.Remove( stain );
		if ( stain.Decal.IsValid() ) stain.Decal.GameObject.Destroy();
	}

	/// <summary>The body that's left behind has the same blood on it.</summary>
	public static void Copy( SkinnedModelRenderer from, SkinnedModelRenderer to )
	{
		if ( !from.IsValid() || !to.IsValid() || from.GetComponent<BloodStains>() is not { } old || Picture is not { } picture ) return;
		var stains = old._stains.ToArray();
		foreach ( var stain in stains )
		{
			float size = stain.Decal.IsValid() ? stain.Decal.Size.x : 0;
			old.Remove( stain );
			if ( size > 0 ) On( to ).Put( stain.Bone, stain.Place, picture, size );
		}
	}

	/// <summary>Blood goes along with what comes off.</summary>
	internal static void Lose( SkinnedModelRenderer body, Gibs lost )
	{
		if ( !body.IsValid() || body.GetComponent<BloodStains>() is not { } stains ) return;
		foreach ( var stain in stains._stains.Where( x => GibSet.IsGone( x.Bone, lost ) ).ToArray() ) stains.Remove( stain );
	}

	protected override void OnPreRender() => Follow();

	void Follow()
	{
		if ( !_body.IsValid() ) return;
		foreach ( var stain in _stains )
			if ( stain.Decal.IsValid() && _body.TryGetBoneTransform( stain.Bone, out var place ) ) stain.Decal.WorldTransform = place.WithScale( 1 ).ToWorld( stain.Place );
	}

	protected override void OnDestroy()
	{
		foreach ( var stain in _stains.ToArray() ) Remove( stain );
	}
}

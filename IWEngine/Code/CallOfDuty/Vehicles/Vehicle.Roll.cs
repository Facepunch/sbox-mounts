namespace IWEngine.CallOfDuty;

// Its wheels and tracks, on every computer by itself
public sealed partial class Vehicle
{
	RollingParts _rolling;
	/// <summary>How far each side has come.</summary>
	float _leftRolled, _rightRolled;
	Transform? _wasAt;
	/// <summary>The materials of its tracks, which are its own.</summary>
	readonly List<(Material Look, RollingTrack Track)> _belts = [];

	/// <summary>Give it tracks of its own, or all tanks of a kind would move theirs together.</summary>
	void StartRolling( GameMount mount, string path )
	{
		_belts.Clear();
		_rolling = IsWreck ? null : (mount.GetByPath( path ) as ModelLoader)?.Rolling;
		// What was there for the model before
		for ( int i = 0; i < Renderer.Materials.Count; i++ ) Renderer.Materials.SetOverride( i, null );
		if ( _rolling is null ) return;
		for ( int i = 0; i < Renderer.Materials.Count; i++ )
		{
			if ( Renderer.Materials.GetOriginal( i ) is not { } look || RollingParts.TrackOf( look.Name ) is not (>= 0 and var track) || track >= _rolling.Tracks.Length ) continue;
			var own = look.CreateCopy();
			Renderer.Materials.SetOverride( i, own );
			_belts.Add( (own, _rolling.Tracks[track]) );
		}
	}

	/// <summary>See how far each side went, which is right however it moves.</summary>
	void Roll()
	{
		var now = WorldTransform;
		if ( _wasAt is { } was && _rolling is { Wheels.Length: > 0 } rolling )
		{
			float ahead = Vector3.Dot( now.Position - was.Position, now.Rotation.Forward ), turned = MathX.DeltaDegrees( was.Rotation.Yaw(), now.Rotation.Yaw() ).DegreeToRadian();
			float side = turned * rolling.Wheels.Max( x => MathF.Abs( x.Middle.y ) );
			// Not when it was put somewhere else
			if ( MathF.Abs( ahead ) + MathF.Abs( side ) < MostRolled ) (_leftRolled, _rightRolled) = (_leftRolled + ahead - side, _rightRolled + ahead + side);
		}
		_wasAt = now;
	}

	void ShowRolling( VehicleRig rig, IReadOnlyList<BoneCollection.Bone> bones )
	{
		if ( _rolling is not { } rolling ) return;
		for ( int i = 0; i < rolling.Wheels.Length && rolling.FirstWheel + i < bones.Count; i++ )
		{
			var wheel = rolling.Wheels[i];
			var (at, rest) = (_pose[wheel.Parent], rig.RestOf( rig.NameOf( wheel.Parent ) ));
			var turn = at.Rotation * rest.Rotation.Inverse;
			float angle = ((wheel.Middle.y > 0 ? _leftRolled : _rightRolled) / wheel.Radius % (MathF.PI * 2)).RadianToDegree();
			Renderer.SetBoneTransform( bones[rolling.FirstWheel + i], new Transform( at.Position + turn * (wheel.Middle - rest.Position), turn * Rotation.FromPitch( angle ) ) );
		}
		foreach ( var (look, track) in _belts ) look.Set( "g_vTexCoordOffset", new Vector2( -track.Rate * (track.IsLeft ? _leftRolled : _rightRolled) % 1, 0 ) );
	}
}

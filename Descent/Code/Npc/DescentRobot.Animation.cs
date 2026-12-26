using System;

namespace Descent;

public sealed partial class DescentRobot
{
	float? _morphEnd;
	[Sync] private float MorphStart { get; set; }
	float _lastMorph;
	bool _morphStarted;
	float _nextMorphTick;

	float? _finishedRemoteMorph;
	void UpdateRemoteMorph()
	{
		if ( _finishedRemoteMorph == MorphStart ) return;
		bool mounted = GameMount.Current?.Pig != null;
		if ( MorphStart <= 0 || !mounted || Time.Now >= MorphStart + MorphDuration( Info.ModelNumber ) )
		{
			EndGeometry();
			// A joining client can inherit disabled renderers even if loading
			// took longer than the entire morph and it never built a buffer.
			int count = RemotePartCount();
			if ( _parts.Length != count ) BindParts( count );
			foreach ( var part in _parts )
			{
				if ( !part.IsValid() ) { BindParts( count ); return; }
				part.Enabled = true;
			}
			if ( mounted ) _finishedRemoteMorph = MorphStart;
			return;
		}
		if ( _morphs is null ) StartGeometry();
		if ( _morphDraw.IsValid() ) _morphDraw.Bounds = BBox.FromPositionAndSize( WorldPosition, VisualRadius * 2 );
	}
	Vector3 _spawnVelocity;
	ModelRenderer[] _parts;
	Vector3[] _angles;
	Rotation[] _rotations;
	bool HasAnimationProfile => _parts is not null;
	static Vector3 Offset( PigFile.PolyModel model, int part )
	{
		var (x, y, z) = model.SubmodelOffsets[part];
		return new Vector3( z, x, y ) * UnitScale;
	}

	internal static Vector3 RestOffset( PigFile.PolyModel model, int part )
	{
		var result = Vector3.Zero;
		for ( int i = 0; part > 0 && i < model.SubmodelCount; i++ )
		{
			result += Offset( model, part );
			part = model.SubmodelParents[part];
		}
		return result;
	}

	int RemotePartCount()
	{
		if ( GameMount.Current?.Pig != null ) return PolyModel.SubmodelCount;
		int count = 0;
		foreach ( var node in GameObject.Children )
			if ( node.Name.StartsWith( "submodel_" ) ) count++;
		return count;
	}

	bool _bindPose;

	void BindParts( int count )
	{
		_bindPose = true;
		Lighting.Applied = default;
		if ( _parts?.Length != count ) _parts = new ModelRenderer[count];
		foreach ( var node in GameObject.Children )
			if ( node.Name.StartsWith( "submodel_" ) && int.TryParse( node.Name.AsSpan( 9 ), out int i ) && (uint)i < _parts.Length )
				_parts[i] = node.GetComponent<ModelRenderer>( true );
	}

	void InitializeModel()
	{
		BindParts( PolyModel.SubmodelCount );
		_angles = new Vector3[_parts.Length];
		_rotations = new Rotation[_parts.Length];
		Array.Fill( _rotations, Rotation.Identity );
		// Authored starts and FIREBALL.C contents are CT_AI. Menu, VJ
		// random children and boss gates retain their own morph policy.
		if ( _placement.IsValid() || _contained || (SkipMenuMorph && !_child && !_generated) ) return;
		MorphStart = _lastMorph = Time.Now + 0.02f;
		_nextMorphTick = Time.Now + 0.03f;
		StartGeometry();
		_morphEnd = MorphStart + MorphDuration( Info.ModelNumber );
	}

	bool Morph()
	{
		if ( !_morphEnd.HasValue ) return false;
		if ( Time.Now >= _morphEnd )
		{
			_morphEnd = null;
			EndGeometry();
			Velocity = _spawnVelocity;
			return false;
		}
		if ( _morphs is null && !Application.IsHeadless ) StartGeometry();
		if ( Time.Now < MorphStart ) return true;
		if ( !_morphStarted )
		{
			_morphStarted = true;
			_spawnVelocity = Velocity;
			PlayClip( 10, WorldPosition, 100, true );
		}
		if ( _morphDraw.IsValid() ) _morphDraw.Bounds = BBox.FromPositionAndSize( WorldPosition, VisualRadius * 2 );
		float dt = Time.Now - _lastMorph;
		if ( Time.Now >= _nextMorphTick )
		{
			_nextMorphTick += 0.03f * (1 + MathF.Floor( (Time.Now - _nextMorphTick) / 0.03f ));
			Velocity = Vector3.Zero;
			_lastMorph = Time.Now;
			SetCollisionAngles( WorldRotation * Rotation.FromAxis( Vector3.Right, 90 * dt )
				* Rotation.FromYaw( 45 * dt ) * Rotation.FromRoll( 22.5f * dt ) );
		}
		return true;
	}

	// descent_animation.lua sourceAngle conjugated by the model's 90 degree yaw.
	static Rotation SourceRotation( Vector3 a )
	{
		const float rad = MathF.PI / 32768;
		var (sp, cp) = MathF.SinCos( a.x * rad );
		var (sb, cb) = MathF.SinCos( a.y * rad );
		var (sh, ch) = MathF.SinCos( a.z * rad );
		var left = new Vector3( sp * sb * ch - cb * sh, cb * ch + sp * sb * sh, sb * cp );
		var up = new Vector3( sb * sh + sp * cb * ch, sp * cb * sh - sb * ch, cb * cp );
		return Rotation.LookAt( left.Cross( up ), up );
	}

	(Vector3 Position, Rotation Rotation) Pose( int part, Vector3 point )
	{
		var model = PolyModel;
		var rotation = Rotation.Identity;
		while ( part > 0 )
		{
			point = Offset( model, part ) + _rotations[part] * point;
			rotation = _rotations[part] * rotation;
			part = model.SubmodelParents[part];
		}
		return (point, rotation);
	}

	internal Vector3? MuzzleEffectPosition( int gun )
	{
		if ( _parts is null || GameMount.Current?.Pig is null || (uint)(gun - 1) >= Info.GunCount ) return null;
		int index = Info.GunSubmodels[gun - 1];
		if ( (uint)index >= _parts.Length ) return null;
		var part = _parts[index];
		return part.IsValid() ? part.WorldTransform.PointToWorld( PolyModelLoader.ToSbox( Info.GunPoints[gun - 1] ) * UnitScale ) : null;
	}

	Vector3? AnimatedGunPosition( int gun )
	{
		int i = gun - 1;
		if ( (uint)i >= Info.GunCount ) return null;
		var pose = Pose( Info.GunSubmodels[i], PolyModelLoader.ToSbox( Info.GunPoints[i] ) * UnitScale );
		return WorldPosition + WorldRotation * (pose.Position * WorldScale.x);
	}

	void Animate( float dt )
	{
		int state = _animationReaction switch
		{
			"flinch" => 4,
			"recoil" => 3,
			_ => _aiGoal switch { 2 or 3 => 1, 4 => 4, 5 => 2, 6 => 3, _ => 0 }
		};
		// descent_animation.lua only changes a joint when an axis moves.
		// Parts are siblings in Sandbox, so a changed ancestor also moves
		// its descendants. POLYOBJ.H allows ten submodels per robot.
		var info = Info;
		int changed = _bindPose ? -1 : 0;
		float step = 4096 * dt * (info.AttackType == 1 ? 24 : state >= 3 ? 4 : 1);
		bool done = true;
		float Move( float value, float target )
		{
			if ( target == value ) return value;
			float delta = (target - value + 98304) % 65536 - 32768;
			if ( MathF.Abs( delta ) > step ) done = false;
			return (value + Math.Clamp( delta, -step, step ) + 65536) % 65536;
		}
		var joints = GameMount.Current.Pig.Joints;
		for ( int gun = 0; gun <= info.GunCount; gun++ )
		{
			var (count, offset) = info.AnimStates[gun, state];
			for ( int j = 0; j < count; j++ )
			{
				var joint = joints[offset + j];
				int i = joint.Part;
				var a = _angles[i];
				var next = new Vector3( Move( a.x, joint.Pitch ), Move( a.y, joint.Bank ), Move( a.z, joint.Heading ) );
				if ( a.x == next.x && a.y == next.y && a.z == next.z ) continue;
				_angles[i] = next;
				_rotations[i] = SourceRotation( next );
				changed |= 1 << i;
			}
		}
		if ( changed != 0 )
		{
			var parents = PolyModel.SubmodelParents;
			for ( int i = 1; i < _parts.Length; i++ )
			{
				int part = i;
				while ( part > 0 && (changed & (1 << part)) == 0 ) part = parents[part];
				if ( part == 0 || !_parts[i].IsValid() ) continue;
				var pose = Pose( i, Vector3.Zero );
				_parts[i].LocalPosition = pose.Position;
				_parts[i].LocalRotation = pose.Rotation;
			}
			_bindPose = false;
		}
		if ( !done ) return;
		if ( _animationReaction is not null )
		{
			_animationReaction = null;
			_aiGoal = state == 4 ? 3 : 5;
		}
		_aiState = _aiGoal;
	}

	// Timings from descent_morph_profiles.lua, keyed by retail model ID.
	static float MorphDuration( int model ) => model switch
	{
		0 => 3.221037f,
		2 => 3.287547f,
		3 => 3.753825f,
		5 => 1.722762f,
		7 => 3.513219f,
		9 => 0.899747f,
		11 => 3.221037f,
		13 => 1.667069f,
		14 => 2.730308f,
		16 => 2.269434f,
		18 => 2.014202f,
		19 => 3.371637f,
		20 => 3.371637f,
		21 => 0.376695f,
		22 => 1.811107f,
		24 => 4.296869f,
		25 => 3.221037f,
		27 => 11.458329f,
		28 => 2.340596f,
		30 => 0.899747f,
		32 => 2.762224f,
		34 => 1.887806f,
		36 => 1.819213f,
		38 => 10.219351f,
		_ => 0
	};
}

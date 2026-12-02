using System;

namespace Source1;

/// <summary>Simulates authored flexible bone tips in world space and poses the renderer's existing bone objects.</summary>
internal sealed class JiggleBones
{
	sealed class Spring( GameObject bone, SourceJiggleBone rule, Transform rest )
	{
		readonly float _cosLimit = MathF.Cos( rule.AngleLimit );
		readonly float _maxDeflection = rule.Length * MathF.Sin( rule.AngleLimit );
		Vector3 _tip, _velocity;

		public void Reset()
		{
			if ( !bone.IsValid() ) return;
			bone.Flags &= ~GameObjectFlags.ProceduralBone;
			bone.LocalTransform = rest;
		}

		public void Step( float dt, bool initialize )
		{
			if ( !bone.IsValid() || !bone.Parent.IsValid() ) return;
			var goal = bone.Parent.WorldTransform.ToWorld( rest );
			var up = goal.Rotation.Up;
			var x = goal.Rotation.Forward;
			var y = goal.Rotation.Left;
			var wanted = goal.Position + rule.Length * up;
			if ( initialize )
			{
				_tip = wanted;
				_velocity = default;
				bone.Flags |= GameObjectFlags.ProceduralBone;
			}

			// A fixed-length tip only springs across the bone's two transverse axes.
			var error = wanted - _tip;
			_velocity += dt * (x * (rule.Stiffness.x * error.Dot( x ) - rule.Damping.x * _velocity.Dot( x ))
				+ y * (rule.Stiffness.y * error.Dot( y ) - rule.Damping.y * _velocity.Dot( y )) + Vector3.Down * rule.TipMass);
			_tip += dt * _velocity;
			var axis = (_tip - goal.Position).Normal;
			if ( axis.Dot( up ) < _cosLimit )
			{
				_tip = wanted + (_tip - wanted).Normal * _maxDeflection;
				axis = (_tip - goal.Position).Normal;
			}
			if ( axis.IsNearZeroLength ) axis = up;
			_tip = goal.Position + axis * rule.Length;
			_velocity -= axis * _velocity.Dot( axis );
			var left = y.Cross( axis ).Normal;
			// Keep roll relative to the moving parent when the view turns between frames.
			if ( left.IsNearZeroLength ) left = x;
			bone.LocalRotation = bone.Parent.WorldRotation.Inverse * Rotation.LookAt( left, axis );
		}
	}

	SkinnedModelRenderer _renderer;
	Model _model;
	Spring[] _springs = [];
	bool _initialize;

	public void Update( SkinnedModelRenderer renderer )
	{
		if ( !renderer.IsValid() || !renderer.Model.IsValid() || !renderer.SceneModel.IsValid() ) return;
		if ( _model != renderer.Model || _renderer != renderer )
		{
			Clear();
			_renderer = renderer;
			_model = renderer.Model;
			if ( _model.GetData<SourceJiggleBone[]>() is { Length: > 0 } rules )
			{
				var springs = new List<Spring>( rules.Length );
				foreach ( var rule in rules )
				{
					var joint = _model.Bones.GetBone( rule.Bone );
					if ( joint?.Parent is null || renderer.GetBoneObject( joint ) is not { IsValid: true } bone
						|| bone.Flags.Contains( GameObjectFlags.ProceduralBone ) ) continue;
					springs.Add( new( bone, rule, joint.Parent.LocalTransform.ToLocal( joint.LocalTransform ) ) );
				}
				_springs = springs.ToArray();
			}
			_initialize = true;
		}
		var dt = MathF.Min( Time.Delta, 1f / 30 );
		foreach ( var spring in _springs ) spring.Step( dt, _initialize );
		_initialize = false;
	}

	public void Clear()
	{
		foreach ( var spring in _springs ) spring.Reset();
		_springs = [];
		_model = null;
		_renderer = null;
	}
}

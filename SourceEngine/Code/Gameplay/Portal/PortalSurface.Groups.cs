namespace Source1.Portals;

public sealed partial class PortalSurface
{
	// An assembly must stay in one physics space. Splitting a joint across
	// the two rooms makes the solver try to close the entire map distance.
	sealed class TravelGroup
	{
		public readonly List<Rigidbody> Bodies = [];
		public readonly Dictionary<Rigidbody, Transform> StepPoses = [];
		public readonly HashSet<GameObject> Roots = [];
		readonly HashSet<Rigidbody> _parts = [];
		readonly HashSet<Joint> _joints = [];
		public GameObject Root { get; private set; }

		public Vector3 MassCenter
		{
			get
			{
				var center = Vector3.Zero;
				var mass = 0f;
				foreach ( var body in Bodies )
				{
					mass += body.Mass;
					center += body.Mass * body.PhysicsBody.MassCenter;
				}
				return mass > 0 ? center / mass : Root.WorldPosition;
			}
		}

		public void Clear()
		{
			Bodies.Clear();
			StepPoses.Clear();
			Roots.Clear();
			_parts.Clear();
			_joints.Clear();
			Root = null;
		}

		void AddRoot( GameObject root )
		{
			// Either end can discover the assembly first on a later tick.
			if ( Roots.Add( root ) && (Root is null || root.Id.CompareTo( Root.Id ) < 0) ) Root = root;
		}

		void Add( Rigidbody body, ModelPhysics model )
		{
			if ( model is null )
			{
				AddRoot( body.GameObject );
				if ( _parts.Add( body ) ) Bodies.Add( body );
				return;
			}

			// All bones belong to the model, even when it has disconnected parts.
			AddRoot( model.GameObject );
			foreach ( var part in model.Bodies )
				if ( _parts.Add( part.Component ) ) Bodies.Add( part.Component );
		}

		public bool Gather( Rigidbody first, ModelPhysics model )
		{
			Clear();
			Add( first, model );
			for ( int i = 0; i < Bodies.Count; ++i )
			{
				var body = Bodies[i];
				if ( !CanMovePart( body, first.IsProxy ) ) return false;
				foreach ( var joint in body.Joints )
				{
					if ( !ConstrainsPosition( joint ) || !_joints.Add( joint ) ) continue;
					var other = joint.Body1 == body.PhysicsBody ? joint.Body2 : joint.Body1;
					var next = other?.GameObject?.GetComponent<Rigidbody>();
					// A joint with no movable counterpart is attached to the world.
					if ( !next.IsValid() || next.PhysicsBody != other ) return false;
					if ( !_parts.Contains( next ) ) Add( next, ModelOf( next ) );
				}
			}
			return true;
		}

		// A joint may break, a prop may be frozen, or a new link may be added
		// between the initial contact and the step that reaches the plane.
		public bool CanMove()
		{
			if ( !Root.IsValid() ) return false;
			int ends = 0;
			foreach ( var body in Bodies )
			{
				if ( !CanMovePart( body ) ) return false;
				foreach ( var joint in body.Joints )
				{
					if ( !ConstrainsPosition( joint ) ) continue;
					if ( !_joints.Contains( joint ) ) return false;
					ends++;
				}
			}
			return ends == _joints.Count * 2;
		}

		static bool CanMovePart( Rigidbody body, bool proxy = false ) => body.IsValid() && body.IsProxy == proxy && Eligible( body ) && body.MotionEnabled && body.PhysicsBody is { IsValid: true };
	}

	static bool ConstrainsPosition( Joint joint ) => joint is not (PhysicsFilter or UprightJoint) && joint.Active && !joint.IsBroken;

	static bool HasConstraint( Rigidbody body )
	{
		if ( body.Joints.Count == 0 ) return false;
		foreach ( var joint in body.Joints )
			if ( ConstrainsPosition( joint ) ) return true;
		return false;
	}

	static ModelPhysics ModelOf( Rigidbody body )
	{
		var model = body.GetComponentInParent<ModelPhysics>();
		if ( !model.IsValid() ) return null;
		foreach ( var part in model.Bodies )
			if ( part.Component == body ) return model;
		return null;
	}

	// Reuse the search storage until a new traveller takes ownership of it.
	TravelGroup _candidate = new();

	void SimulateBody( Rigidbody body, Vector3? previousCenter = null )
	{
		if ( !body.IsValid() || _seen.Contains( body.GameObject ) || !Eligible( body ) ) return;
		if ( body.IsProxy && Application.IsHeadless ) return;
		var model = ModelOf( body );
		if ( model is null && !HasConstraint( body ) )
		{
			_seen.Add( body.GameObject );
			if ( body.IsProxy ) Observe( body.GameObject, body, null, null );
			else Simulate( body.GameObject, body, null, previousCenter: previousCenter );
			return;
		}

		var group = _candidate;
		var movable = group.Gather( body, model );
		foreach ( var member in group.Bodies )
			if ( member.IsValid() ) _seen.Add( member.GameObject );
		if ( !movable ) return;
		_seen.Add( group.Root );
		if ( body.IsProxy ) Observe( group.Root, group.Bodies[0], null, group );
		else Simulate( group.Root, group.Bodies[0], null, group, previousCenter );
	}
}

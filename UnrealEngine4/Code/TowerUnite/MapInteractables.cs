using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class MapLightData
{
	public int ActorIndex;
	public string Kind = "Point";
	public Vector3 Position;
	public Rotation Rotation;
	public Color Color;
	public float Intensity;
	public float Radius;
	public float InnerCone;
	public float OuterCone;
	public bool CastShadows;
	public List<int> ActorIndices = [];
}

static class MapLightPoolStore
{
	static readonly Dictionary<int, List<MapLightData>> Pending = [];
	static int _nextId;

	public static int Create()
	{
		var id = ++_nextId;
		Pending[id] = [];
		return id;
	}

	public static void Add( int poolId, UnrealEngine4.Formats.UeLight light )
	{
		if ( !Pending.TryGetValue( poolId, out var list ) ) return;
		if ( light.ActorExportIndex <= 0 ) return;
		var isPoint = light.Kind.Equals( "Point", StringComparison.OrdinalIgnoreCase );
		var isSpot = light.Kind.Equals( "Spot", StringComparison.OrdinalIgnoreCase );
		var isRect = light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase );
		if ( !isPoint && !isSpot && !isRect ) return;
		var transform = Ue4Convert.ToTransform( light.Transform );
		list.Add( new MapLightData
		{
			ActorIndex = light.ActorExportIndex,
			Kind = isPoint ? "Point" : "Spot",
			Position = transform.Position,
			Rotation = transform.Rotation,
			Color = Ue4Convert.ToColor( light.Color ),
			// Interior lamps sit well below the 5000 used outdoors; a straight division clamps them all to nothing.
			Intensity = Math.Clamp( MathF.Pow( MathF.Max( light.Intensity, 0f ) / 5000f, 0.35f ), 0.05f, 4f ),
			Radius = MathF.Min( light.AttenuationRadius * Ue4Convert.InchesPerCentimeter, 12000f ),
			InnerCone = isRect ? 80f : light.InnerConeAngle,
			OuterCone = isRect ? 89f : light.OuterConeAngle,
			CastShadows = light.CastShadows
		} );
	}

	public static bool TryGet( int id, out List<MapLightData> list ) => Pending.TryGetValue( id, out list! );

	public static void Remove( int id ) => Pending.Remove( id );
}

public sealed class TowerUniteLightPool : Component
{
	// After merging, the whole Plaza fits under this and every lamp stays on: measured at the same GPU cost as a
	// few dozen, with no lamps ever switching. Bigger maps fall back to a moving pool of the nearest ones.
	const int AllOnLimit = 6000;
	const int PoolSize = 512;
	const float RefreshInterval = 0.2f;
	const float MoveThreshold = 24f;
	// A lamp already on stays on until a newcomer is clearly closer, so walking back and forth does not flicker it.
	const float Hysteresis = 160f;
	const float FadeTime = 0.2f;

	sealed class LogicalLight
	{
		public readonly List<int> ActorIndices = [];
		public PointLight? Point;
		public SpotLight? Spot;
		public string Kind = "Point";
		public Vector3 Position;
		public Rotation Rotation;
		public Color Color;
		public float Intensity;
		public float Radius;
		public float InnerCone;
		public float OuterCone;
		public bool CastShadows;
		public bool Enabled = true;
	}

	sealed class Slot
	{
		public PointLight? Point;
		public SpotLight? Spot;
		public LogicalLight? Target;
		public LogicalLight? Shown;
		public float Alpha;
	}

	[Property] public int PoolId { get; set; }

	readonly List<LogicalLight> _lights = [];
	readonly List<LogicalLight> _candidates = [];
	readonly HashSet<LogicalLight> _targets = [];
	readonly Slot[] _slots = new Slot[PoolSize];
	Vector3 _lastFocus;
	float _lastRefresh;
	bool _hasFocus;
	bool _initialized;
	bool _allOn;
	LogicalLight? _shadowLight;

	internal static readonly Dictionary<int, TowerUniteLightPool> Runtime = [];

	public override string ToString() => $"TowerUniteLightPool lights={_lights.Count}";

	protected override void OnStart() => EnsureInitialized();

	void EnsureInitialized()
	{
		if ( _initialized ) return;
		_initialized = true;
		Runtime[PoolId] = this;
		if ( MapLightPoolStore.TryGet( PoolId, out var defs ) )
		{
			foreach ( var data in MergeCoLocated( defs ) )
			{
				_lights.Add( new LogicalLight
				{
					Kind = data.Kind,
					Position = data.Position,
					Rotation = data.Rotation,
					Color = data.Color,
					Intensity = data.Intensity,
					Radius = data.Radius,
					InnerCone = data.InnerCone,
					OuterCone = data.OuterCone,
					CastShadows = data.CastShadows,
					Enabled = true
				} );
				_lights[^1].ActorIndices.AddRange( data.ActorIndices );
			}
		}
		if ( _lights.Count <= AllOnLimit )
		{
			_allOn = true;
			for ( var i = 0; i < _lights.Count; i++ )
			{
				var logical = _lights[i];
				var go = FindOrCreateChild( $"MapLight{i}" );
				if ( logical.Kind.Equals( "Spot", StringComparison.OrdinalIgnoreCase ) )
				{
					var spot = go.AddComponent<SpotLight>();
					spot.WorldPosition = logical.Position;
					spot.WorldRotation = logical.Rotation;
					spot.Radius = logical.Radius;
					spot.LightColor = logical.Color;
					spot.Intensity = logical.Intensity;
					spot.ConeInner = logical.InnerCone;
					spot.ConeOuter = logical.OuterCone;
					spot.Shadows = false;
					logical.Spot = spot;
				}
				else
				{
					var point = go.AddComponent<PointLight>();
					point.WorldPosition = logical.Position;
					point.Radius = logical.Radius;
					point.LightColor = logical.Color;
					point.Intensity = logical.Intensity;
					point.Shadows = false;
					logical.Point = point;
				}
			}
			return;
		}
		for ( var i = 0; i < PoolSize; i++ )
		{
			var slot = new Slot();
			var pointGo = FindOrCreateChild( $"MapLight{i}" );
			slot.Point = pointGo.GetComponent<PointLight>() ?? pointGo.AddComponent<PointLight>();
			slot.Point.Enabled = false;
			var spotGo = FindOrCreateChild( $"MapSpotLight{i}" );
			slot.Spot = spotGo.GetComponent<SpotLight>() ?? spotGo.AddComponent<SpotLight>();
			slot.Spot.Enabled = false;
			_slots[i] = slot;
		}
	}

	protected override void OnDestroy()
	{
		if ( Runtime.TryGetValue( PoolId, out var existing ) && ReferenceEquals( existing, this ) )
			Runtime.Remove( PoolId );
	}

	GameObject FindOrCreateChild( string name )
	{
		foreach ( var candidate in GameObject.Children )
			if ( candidate.Name == name ) return candidate;
		return new GameObject( GameObject, true, name );
	}

	public void SetLightsEnabled( IReadOnlyList<int> actorIndices, bool enabled )
	{
		EnsureInitialized();
		if ( actorIndices.Count == 0 ) return;
		var actors = new HashSet<int>( actorIndices );
		var changed = false;
		foreach ( var logical in _lights )
		{
			if ( logical.Enabled == enabled || !logical.ActorIndices.Any( actors.Contains ) ) continue;
			logical.Enabled = enabled;
			changed = true;
		}
		if ( !changed ) return;
		if ( _allOn )
		{
			foreach ( var logical in _lights )
			{
				if ( logical.Point is not null ) logical.Point.Enabled = logical.Enabled;
				if ( logical.Spot is not null ) logical.Spot.Enabled = logical.Enabled;
			}
			return;
		}
		Refresh();
	}

	protected override void OnUpdate()
	{
		EnsureInitialized();
		if ( _allOn )
		{
			// One shadowed lamp near the camera, as in the pooled path; shadow maps are too costly to repeat.
			var focus = FocusPosition();
			if ( Time.Now - _lastRefresh < RefreshInterval ) return;
			if ( _hasFocus && Vector3.DistanceBetween( _lastFocus, focus ) < MoveThreshold ) return;
			_lastFocus = focus;
			_lastRefresh = Time.Now;
			_hasFocus = true;
			LogicalLight? nearest = null;
			var nearestDistance = float.MaxValue;
			foreach ( var logical in _lights )
			{
				if ( !logical.Enabled || !logical.CastShadows ) continue;
				var distance = Vector3.DistanceBetween( logical.Position, focus );
				if ( distance < nearestDistance ) { nearestDistance = distance; nearest = logical; }
			}
			if ( ReferenceEquals( nearest, _shadowLight ) ) return;
			if ( _shadowLight is not null )
			{
				if ( _shadowLight.Point is not null ) _shadowLight.Point.Shadows = false;
				if ( _shadowLight.Spot is not null ) _shadowLight.Spot.Shadows = false;
			}
			_shadowLight = nearest;
			if ( nearest is not null )
			{
				if ( nearest.Point is not null ) nearest.Point.Shadows = true;
				if ( nearest.Spot is not null ) nearest.Spot.Shadows = true;
			}
			return;
		}
		var focusPosition = FocusPosition();
		if ( !_hasFocus )
		{
			Refresh();
		}
		else if ( Time.Now - _lastRefresh >= RefreshInterval && Vector3.DistanceBetween( _lastFocus, focusPosition ) >= MoveThreshold )
		{
			Refresh();
		}
		UpdateFade( focusPosition );
	}

	void Refresh()
	{
		var focus = FocusPosition();
		_lastFocus = focus;
		_lastRefresh = Time.Now;
		_hasFocus = true;

		_candidates.Clear();
		foreach ( var light in _lights )
			if ( light.Enabled ) _candidates.Add( light );
		_candidates.Sort( ( a, b ) => Score( a, focus ).CompareTo( Score( b, focus ) ) );

		// Lamps that are already on keep their slot while they are near the cut-off; the rest go to the nearest.
		var boundary = _candidates.Count > PoolSize ? Score( _candidates[PoolSize - 1], focus ) + Hysteresis : float.MaxValue;
		var desired = new List<LogicalLight>( PoolSize );
		var kept = new HashSet<LogicalLight>();
		foreach ( var light in _candidates )
		{
			if ( desired.Count >= PoolSize ) break;
			if ( _targets.Contains( light ) && Score( light, focus ) <= boundary )
			{
				desired.Add( light );
				kept.Add( light );
			}
		}
		foreach ( var light in _candidates )
		{
			if ( desired.Count >= PoolSize ) break;
			if ( !kept.Contains( light ) ) desired.Add( light );
		}

		_targets.Clear();
		foreach ( var light in desired ) _targets.Add( light );
		foreach ( var slot in _slots )
			if ( slot.Target is not null && !_targets.Contains( slot.Target ) ) slot.Target = null;

		foreach ( var light in desired )
		{
			var assigned = false;
			foreach ( var slot in _slots )
				if ( ReferenceEquals( slot.Target, light ) ) { assigned = true; break; }
			if ( assigned ) continue;
			foreach ( var slot in _slots )
				if ( slot.Target is null ) { slot.Target = light; break; }
		}
	}

	static float Score( LogicalLight light, Vector3 focus ) =>
		Vector3.DistanceBetween( light.Position, focus ) - light.Radius * 0.25f;

	void UpdateFade( Vector3 focus )
	{
		var step = Time.Delta / FadeTime;
		var shadowSlot = -1;
		foreach ( var slot in _slots )
		{
			if ( slot.Target == slot.Shown )
			{
				slot.Alpha = MathF.Min( 1f, slot.Alpha + step );
			}
			else
			{
				slot.Alpha = MathF.Max( 0f, slot.Alpha - step );
				if ( slot.Alpha <= 0f )
				{
					if ( slot.Shown is not null ) Disable( slot );
					slot.Shown = slot.Target;
					if ( slot.Shown is not null ) Apply( slot );
				}
			}
			if ( slot.Shown is { CastShadows: true } && shadowSlot < 0 ) shadowSlot = Array.IndexOf( _slots, slot );
		}

		for ( var i = 0; i < _slots.Length; i++ )
		{
			var slot = _slots[i];
			if ( slot.Shown is null ) continue;
			var t = slot.Alpha;
			var fade = t * t * ( 3f - 2f * t );
			var shadows = i == shadowSlot;
			if ( slot.Shown.Kind.Equals( "Spot", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( slot.Spot is null ) continue;
				slot.Spot.Intensity = slot.Shown.Intensity * fade;
				slot.Spot.Shadows = shadows;
			}
			else
			{
				if ( slot.Point is null ) continue;
				slot.Point.Intensity = slot.Shown.Intensity * fade;
				slot.Point.Shadows = shadows;
			}
		}
	}

	void Apply( Slot slot )
	{
		var logical = slot.Shown!;
		var useSpot = logical.Kind.Equals( "Spot", StringComparison.OrdinalIgnoreCase );
		if ( useSpot )
		{
			if ( slot.Point is not null ) slot.Point.Enabled = false;
			if ( slot.Spot is null ) return;
			slot.Spot.WorldPosition = logical.Position;
			slot.Spot.WorldRotation = logical.Rotation;
			slot.Spot.Radius = logical.Radius;
			slot.Spot.LightColor = logical.Color;
			slot.Spot.Intensity = 0f;
			slot.Spot.ConeInner = logical.InnerCone;
			slot.Spot.ConeOuter = logical.OuterCone;
			slot.Spot.Enabled = true;
		}
		else
		{
			if ( slot.Spot is not null ) slot.Spot.Enabled = false;
			if ( slot.Point is null ) return;
			slot.Point.WorldPosition = logical.Position;
			slot.Point.Radius = logical.Radius;
			slot.Point.LightColor = logical.Color;
			slot.Point.Intensity = 0f;
			slot.Point.Enabled = true;
		}
	}

	static void Disable( Slot slot )
	{
		if ( slot.Point is not null ) slot.Point.Enabled = false;
		if ( slot.Spot is not null ) slot.Spot.Enabled = false;
	}

	// Fixtures often carry several bulbs at the same spot (and some blueprints stack a dozen default lights at
	// their origin). One lamp with the summed output looks the same and frees the slot for another fixture.
	const float MergeDistance = 30f;

	sealed class LightGroup
	{
		public string Kind = "Point";
		public Vector3 Position;
		public Rotation Rotation;
		public Color Color;
		public float Weight;
		public float Intensity;
		public float Radius;
		public float InnerCone;
		public float OuterCone;
		public bool CastShadows;
		public readonly List<int> ActorIndices = [];
	}

	static List<MapLightData> MergeCoLocated( List<MapLightData> defs )
	{
		var cell = MergeDistance;
		var buckets = new Dictionary<(int, int, int), List<LightGroup>>();
		var groups = new List<LightGroup>();
		foreach ( var data in defs )
		{
			var gx = (int)MathF.Floor( data.Position.x / cell );
			var gy = (int)MathF.Floor( data.Position.y / cell );
			var gz = (int)MathF.Floor( data.Position.z / cell );
			LightGroup? found = null;
			for ( var dx = -1; dx <= 1 && found is null; dx++ )
			for ( var dy = -1; dy <= 1 && found is null; dy++ )
			for ( var dz = -1; dz <= 1 && found is null; dz++ )
			{
				if ( !buckets.TryGetValue( ( gx + dx, gy + dy, gz + dz ), out var list ) ) continue;
				foreach ( var candidate in list )
				{
					if ( candidate.Kind == data.Kind && Vector3.DistanceBetween( candidate.Position, data.Position ) <= MergeDistance )
					{
						found = candidate;
						break;
					}
				}
			}
			if ( found is null )
			{
				found = new LightGroup { Kind = data.Kind, Position = data.Position, Rotation = data.Rotation, Color = data.Color, Weight = 1f, Radius = data.Radius, InnerCone = data.InnerCone, OuterCone = data.OuterCone };
				groups.Add( found );
				if ( !buckets.TryGetValue( ( gx, gy, gz ), out var own ) ) buckets[( gx, gy, gz )] = own = [];
				own.Add( found );
			}
			// Weight by output so the merged colour matches the sum of the parts.
			var weight = MathF.Max( data.Intensity, 0.01f );
			found.Position = ( found.Position * found.Weight + data.Position * weight ) / ( found.Weight + weight );
			found.Color = new Color(
				( found.Color.r * found.Weight + data.Color.r * weight ) / ( found.Weight + weight ),
				( found.Color.g * found.Weight + data.Color.g * weight ) / ( found.Weight + weight ),
				( found.Color.b * found.Weight + data.Color.b * weight ) / ( found.Weight + weight ),
				1f );
			found.Weight += weight;
			found.Intensity = MathF.Min( found.Intensity + data.Intensity, 4f );
			if ( data.Radius > found.Radius )
			{
				found.Radius = data.Radius;
				found.InnerCone = data.InnerCone;
				found.OuterCone = data.OuterCone;
				found.Rotation = data.Rotation;
			}
			found.CastShadows |= data.CastShadows;
			found.ActorIndices.Add( data.ActorIndex );
		}
		var merged = new List<MapLightData>( groups.Count );
		foreach ( var g in groups )
			merged.Add( new MapLightData
			{
				ActorIndex = g.ActorIndices[0],
				Kind = g.Kind,
				Position = g.Position,
				Rotation = g.Rotation,
				Color = g.Color,
				Intensity = g.Intensity,
				Radius = g.Radius,
				InnerCone = g.InnerCone,
				OuterCone = g.OuterCone,
				CastShadows = g.CastShadows,
				ActorIndices = g.ActorIndices
			} );
		return merged;
	}

	static Vector3 FocusPosition()
	{
		var camera = Game.ActiveScene?.Camera;
		return camera is not null && camera.IsValid() ? camera.WorldPosition : Vector3.Zero;
	}
}

public enum TowerUniteDoorMotion
{
	Skeletal,
	Slide,
	Swing
}

public sealed class TowerUniteDoor : Component, Component.IPressable
{
	[Property] public TowerUniteDoorMotion Motion { get; set; }
	[Property] public GameObject VisualRoot { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public string OpenSequence { get; set; } = string.Empty;
	[Property] public string CloseSequence { get; set; } = string.Empty;
	[Property] public Vector3 SlideOffset { get; set; }
	[Property] public float SwingYaw { get; set; }
	[Property] public Vector3 ColliderHinge { get; set; }
	[Property] public float ColliderYaw { get; set; }
	[Property] public float Duration { get; set; } = 1.2f;
	[Property] public bool HideColliderWhenOpen { get; set; }
	[Property] public bool IsOpen { get; set; }

	Vector3 _closedWorldPosition;
	Rotation _closedRotation;
	BoxCollider? _collider;
	float _progress;
	bool _moving;
	bool _opening;
	bool _sequenceReady;
	bool _initialized;
	string _sequenceName = string.Empty;

	protected override void OnStart() => EnsureInitialized();

	void EnsureInitialized()
	{
		if ( _initialized ) return;
		_initialized = true;
		_moving = false;
		_opening = false;
		_progress = 0f;
		_collider = GameObject.GetComponent<BoxCollider>();
		if ( VisualRoot.IsValid() )
		{
			_closedWorldPosition = VisualRoot.WorldPosition;
			_closedRotation = VisualRoot.WorldRotation;
		}
		ApplyPose( true );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		new( IsOpen ? "Close door" : "Open door", "door_front", null );

	bool IPressable.CanPress( IPressable.Event e ) => !_moving;

	bool IPressable.Press( IPressable.Event e )
	{
		Toggle();
		return true;
	}

	bool IPressable.Pressing( IPressable.Event e ) => false;

	void IPressable.Release( IPressable.Event e ) { }

	void Toggle()
	{
		EnsureInitialized();
		if ( _moving ) return;
		IsOpen = !IsOpen;
		_opening = IsOpen;
		_progress = 0f;
		_moving = true;
		ApplyPose( true );
	}

	protected override void OnUpdate()
	{
		EnsureInitialized();
		if ( !_moving )
		{
			if ( Motion == TowerUniteDoorMotion.Skeletal && !_sequenceReady ) ApplyPose( true );
			return;
		}
		_progress = MathF.Min( 1f, _progress + Time.Delta / MathF.Max( 0.05f, Duration ) );
		ApplyPose( false );
		if ( _progress >= 1f )
		{
			_moving = false;
			ApplyPose( false );
		}
	}

	void ApplyPose( bool forceSequence )
	{
		var eased = _progress * _progress * ( 3f - 2f * _progress );
		var openAmount = _moving ? ( _opening ? eased : 1f - eased ) : ( IsOpen ? 1f : 0f );
		if ( Motion == TowerUniteDoorMotion.Skeletal )
		{
			try { ApplySkeletalPose( openAmount, forceSequence ); }
			catch ( Exception )
			{
				// Keep interaction alive if a renderer sequence is not available.
			}
			if ( HideColliderWhenOpen )
			{
				if ( _collider is not null ) _collider.Enabled = !IsOpen;
			}
			else
			{
				try { RotateColliderAroundHinge( ColliderYaw * openAmount ); }
				catch ( Exception ) { }
			}
			return;
		}
		try
		{
			switch ( Motion )
			{
				case TowerUniteDoorMotion.Slide:
					if ( VisualRoot.IsValid() )
						VisualRoot.WorldPosition = _closedWorldPosition + SlideOffset * openAmount;
					break;
				case TowerUniteDoorMotion.Swing:
					if ( VisualRoot.IsValid() )
						VisualRoot.WorldRotation = _closedRotation * Rotation.FromYaw( SwingYaw * openAmount );
					break;
			}
		}
		catch ( Exception )
		{
			// Keep interaction alive if a renderer sequence is not available.
		}
	}

	void ApplySkeletalPose( float openAmount, bool forceSequence )
	{
		if ( Renderer is null ) return;
		var name = _moving ? ( _opening ? OpenSequence : CloseSequence ) : ( IsOpen ? OpenSequence : CloseSequence );
		if ( string.IsNullOrEmpty( name ) ) return;
		var normalized = _moving ? openAmount : 1f;
		var sequence = Renderer.Sequence;
		if ( _sequenceName != name || forceSequence )
		{
			sequence.Name = name;
			_sequenceName = name;
		}
		sequence.PlaybackRate = 0f;
		sequence.TimeNormalized = Math.Clamp( normalized, 0f, 1f );
		_sequenceReady = true;
	}

	void RotateColliderAroundHinge( float yaw )
	{
		var rotation = Rotation.FromYaw( yaw );
		GameObject.LocalRotation = rotation;
		GameObject.LocalPosition = ColliderHinge - rotation * ColliderHinge;
	}
}

sealed class MapSwitchGroupData
{
	public int PoolId;
	public int[] LightActors = [];
	public bool IsOn = true;
	public readonly List<LightSwitchInteraction> Switches = [];
	public readonly List<(Material Material, float OnScale, Vector3 OnTint)> EmissiveMaterials = [];

	public void SetEmissiveEnabled( bool enabled )
	{
		foreach ( var (material, onScale, onTint) in EmissiveMaterials )
		{
			material.Set( "g_flEmissiveScale", enabled ? onScale : 0f );
			material.Set( "g_vColorTint", enabled ? onTint : Vector3.Zero );
		}
	}
}

static class MapSwitchGroupStore
{
	static readonly Dictionary<int, MapSwitchGroupData> Pending = [];
	static int _nextId;

	public static int Create( int poolId, IReadOnlyList<int> lightActors )
	{
		var id = ++_nextId;
		Pending[id] = new MapSwitchGroupData { PoolId = poolId, LightActors = lightActors.ToArray() };
		return id;
	}

	public static bool TryGet( int id, out MapSwitchGroupData data ) => Pending.TryGetValue( id, out data! );

	public static void AddEmissiveMaterial( int id, Material material, float onScale, Vector3 onTint )
	{
		if ( Pending.TryGetValue( id, out var data ) )
			data.EmissiveMaterials.Add( (material, onScale, onTint) );
	}

	public static void Remove( int id ) => Pending.Remove( id );
}

public sealed class LightSwitchInteraction : Component, Component.IPressable
{
	[Property] public int GroupId { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public string OnSequence { get; set; } = "lightswitch_on";
	[Property] public string OffSequence { get; set; } = "lightswitch_off";

	int _progress;
	bool _moving;
	bool _targetOn = true;
	bool _sequenceReady;
	bool _initialized;
	string _sequenceName = string.Empty;

	protected override void OnStart() => EnsureInitialized();

	void EnsureInitialized()
	{
		if ( _initialized ) return;
		_initialized = true;
		if ( MapSwitchGroupStore.TryGet( GroupId, out var group ) )
		{
			if ( !group.Switches.Contains( this ) ) group.Switches.Add( this );
			_targetOn = group.IsOn;
		}
		_moving = false;
		_progress = 4;
		ApplyPose( true );
	}

	public void PlayState( bool on )
	{
		EnsureInitialized();
		_targetOn = on;
		_progress = 0;
		_moving = true;
		ApplyPose( true );
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) =>
		new( _targetOn ? "Turn lights off" : "Turn lights on", "lightbulb", null );

	bool IPressable.CanPress( IPressable.Event e ) => !_moving;

	bool IPressable.Press( IPressable.Event e )
	{
		EnsureInitialized();
		if ( _moving ) return false;
		if ( !MapSwitchGroupStore.TryGet( GroupId, out var group ) ) return false;
		group.IsOn = !group.IsOn;
		if ( TowerUniteLightPool.Runtime.TryGetValue( group.PoolId, out var pool ) )
			pool.SetLightsEnabled( group.LightActors, group.IsOn );
		group.SetEmissiveEnabled( group.IsOn );
		var switches = group.Switches.ToArray();
		foreach ( var sw in switches ) sw.PlayState( group.IsOn );
		return true;
	}

	bool IPressable.Pressing( IPressable.Event e ) => false;

	void IPressable.Release( IPressable.Event e ) { }

	protected override void OnUpdate()
	{
		EnsureInitialized();
		if ( !_moving )
		{
			if ( !_sequenceReady ) ApplyPose( true );
			return;
		}
		_progress = Math.Min( 4, _progress + 1 );
		ApplyPose( false );
		if ( _progress >= 4 )
		{
			_moving = false;
			ApplyPose( false );
		}
	}

	void ApplyPose( bool forceSequence )
	{
		if ( Renderer is null ) return;
		try
		{
			var name = _targetOn ? OnSequence : OffSequence;
			var sequence = Renderer.Sequence;
			if ( _sequenceName != name || forceSequence )
			{
				sequence.Name = name;
				_sequenceName = name;
			}
			sequence.PlaybackRate = 0f;
			sequence.TimeNormalized = _moving ? Math.Clamp( _progress / 4f, 0f, 1f ) : 1f;
			_sequenceReady = true;
		}
		catch ( Exception )
		{
			// Keep the switch usable even if the animation sequence is unavailable.
		}
	}
}

using System.Collections.Generic;

namespace Source1.R2;

[Hide]
public sealed class RespawnMapParticles : Component, Component.DontExecuteOnServer
{
	public struct Placement
	{
		public string Effect { get; set; }
		public Transform Transform { get; set; }
		public Vector3? EndPoint { get; set; }
	}

	[Property, Hide] public List<Placement> Placements { get; set; } = [];

	private const float ActivationRadius = 2560f;
	private const float ReleaseScale = 1.1f;

	// PCF maximum draw distances for mist that extends beyond the normal streaming radius.
	private static readonly Dictionary<string, float> MistDistances = new( System.StringComparer.OrdinalIgnoreCase )
	{
		["env_ground_fog_far"] = 20000f,
		["P_env_steam_humid_ground"] = 3500f,
		["P_env_steam_humid_ground_thick"] = 3500f
	};

	private const float RefreshInterval = 0.25f;
	private const int StartsPerFrame = 4;
	private const float SpawnRetryDelay = 1f;

	private readonly Dictionary<int, GameObject> _active = [];
	private readonly Dictionary<int, float> _retryAt = [];
	private readonly List<(int Index, float DistanceSquared)> _pending = [];
	private RealTimeSince _sinceRefresh;

	protected override void OnEnabled() => _sinceRefresh = RefreshInterval;

	protected override void OnUpdate()
	{
		if ( Scene.Camera is not { IsValid: true } camera ) return;

		if ( _sinceRefresh >= RefreshInterval )
		{
			_sinceRefresh = 0f;
			Refresh( WorldTransform.PointToLocal( camera.WorldPosition ) );
		}

		for ( var i = 0; i < StartsPerFrame && _pending.Count > 0; i++ )
		{
			var index = _pending[^1].Index;
			_pending.RemoveAt( _pending.Count - 1 );
			var placement = Placements[index];
			var transform = WorldTransform.ToWorld( placement.Transform );
			Vector3? end = placement.EndPoint is { } point ? WorldTransform.PointToWorld( point ) : null;
			var effect = MountedEffects.Spawn( placement.Effect, transform, "r2", end );

			if ( !effect.IsValid() )
			{
				if ( !_retryAt.TryAdd( index, RealTime.Now + SpawnRetryDelay ) )
				{
					_retryAt[index] = float.PositiveInfinity;
					Log.Warning( $"Map particle could not be spawned: {placement.Effect}" );
				}
				continue;
			}

			// Keep finished effects registered until the camera leaves.
			_retryAt.Remove( index );
			_active.Add( index, effect );

			effect.Flags |= GameObjectFlags.NotSaved;
			effect.SetParent( GameObject, true );
		}
	}

	private void Refresh( Vector3 camera )
	{
		_pending.Clear();
		for ( var i = 0; i < Placements.Count; i++ )
		{
			var placement = Placements[i];
			var distance = camera.DistanceSquared( placement.Transform.Position );
			var radius = MistDistances.GetValueOrDefault( placement.Effect, ActivationRadius );
			if ( _active.TryGetValue( i, out var effect ) )
			{
				var releaseRadius = radius * ReleaseScale;
				if ( distance <= releaseRadius * releaseRadius ) continue;
				if ( effect.IsValid() ) effect.Destroy();
				_active.Remove( i );
			}
			else if ( distance > radius * radius )
			{
				_retryAt.Remove( i );
			}
			else if ( !_retryAt.TryGetValue( i, out var retryAt ) || RealTime.Now >= retryAt )
			{
				_pending.Add( (i, distance) );
			}
		}

		_pending.Sort( static ( a, b ) => b.DistanceSquared.CompareTo( a.DistanceSquared ) );
	}

	protected override void OnDisabled()
	{
		foreach ( var effect in _active.Values )
			if ( effect.IsValid() ) effect.Destroy();

		_active.Clear();
		_retryAt.Clear();
		_pending.Clear();
	}
}

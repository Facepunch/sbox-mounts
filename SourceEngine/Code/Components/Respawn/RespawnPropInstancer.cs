using System;
using System.Collections.Generic;
using Sandbox;

namespace Source1.R2;

/// <summary>
/// Renders batched non-colliding Titanfall 2 static props through GPU-instanced <see cref="SceneModelInstances"/>
/// spatial chunks, with zero-allocation per-chunk AABB distance culling against the active camera.
/// </summary>
[Hide]
public sealed class RespawnPropInstancer : Component, Component.ExecuteInEditor
{
	public struct ChunkBatch
	{
		public Model Model { get; set; }
		public bool CastShadows { get; set; }
		public float MaxDrawDistance { get; set; }
		public Vector3 BoundsMins { get; set; }
		public Vector3 BoundsMaxs { get; set; }
		public Transform[] Transforms { get; set; }
	}

	private struct RuntimeBatch
	{
		public SceneModelInstances Instances;
		public Vector3 BoundsMins;
		public Vector3 BoundsMaxs;
		public float MaxDrawDistanceSq;
		public bool Visible;
	}

	[Property] public List<ChunkBatch> Batches { get; set; } = [];

	private const float CameraMoveThresholdSq = 256f;

	private readonly List<RuntimeBatch> _runtime = [];
	private readonly List<int> _cullableIndices = [];
	private Vector3 _lastCameraLocal;
	private bool _hasCameraSample;

	protected override void OnEnabled()
	{
		ClearInstances();
		if ( Scene?.SceneWorld is not { } world || Batches is not { Count: > 0 } )
			return;

		var transform = WorldTransform;
		_runtime.Capacity = Batches.Count;
		for ( var i = 0; i < Batches.Count; i++ )
		{
			var batch = Batches[i];
			if ( batch.Model is not { IsValid: true, IsError: false } || batch.Transforms is not { Length: > 0 } )
				continue;

			var instances = new SceneModelInstances( world, batch.Model )
			{
				Transform = transform,
				RenderingEnabled = true
			};
			instances.Flags.CastShadows = batch.CastShadows;
			instances.SetInstances( batch.Transforms );

			var maxDistSq = batch.MaxDrawDistance > 0f ? batch.MaxDrawDistance * batch.MaxDrawDistance : 0f;
			if ( maxDistSq > 0f )
				_cullableIndices.Add( _runtime.Count );

			_runtime.Add( new RuntimeBatch
			{
				Instances = instances,
				BoundsMins = batch.BoundsMins,
				BoundsMaxs = batch.BoundsMaxs,
				MaxDrawDistanceSq = maxDistSq,
				Visible = true
			} );
		}

		UpdateVisibility();
	}

	protected override void OnUpdate()
	{
		if ( _cullableIndices.Count == 0 )
			return;

		UpdateVisibility();
	}

	protected override void OnDisabled() => ClearInstances();

	protected override void OnDestroy() => ClearInstances();

	private void UpdateVisibility()
	{
		if ( Scene is null || Scene.IsEditor || Scene.Camera is not { IsValid: true } camera )
		{
			ShowAll();
			return;
		}

		var cameraLocal = WorldTransform.PointToLocal( camera.WorldPosition );
		if ( _hasCameraSample && (cameraLocal - _lastCameraLocal).LengthSquared < CameraMoveThresholdSq )
			return;
		_lastCameraLocal = cameraLocal;
		_hasCameraSample = true;

		for ( var c = 0; c < _cullableIndices.Count; c++ )
		{
			var i = _cullableIndices[c];
			var entry = _runtime[i];
			var visible = DistanceSquaredToBox( cameraLocal, entry.BoundsMins, entry.BoundsMaxs ) <= entry.MaxDrawDistanceSq;
			if ( visible == entry.Visible )
				continue;

			entry.Instances.RenderingEnabled = visible;
			entry.Visible = visible;
			_runtime[i] = entry;
		}
	}

	private void ShowAll()
	{
		_hasCameraSample = false;
		for ( var i = 0; i < _runtime.Count; i++ )
		{
			var entry = _runtime[i];
			if ( entry.Visible )
				continue;

			entry.Instances.RenderingEnabled = true;
			entry.Visible = true;
			_runtime[i] = entry;
		}
	}

	private void ClearInstances()
	{
		for ( var i = 0; i < _runtime.Count; i++ )
			_runtime[i].Instances?.Delete();

		_runtime.Clear();
		_cullableIndices.Clear();
		_hasCameraSample = false;
	}

	private static float DistanceSquaredToBox( Vector3 point, Vector3 mins, Vector3 maxs )
	{
		var dx = point.x < mins.x ? mins.x - point.x : point.x > maxs.x ? point.x - maxs.x : 0f;
		var dy = point.y < mins.y ? mins.y - point.y : point.y > maxs.y ? point.y - maxs.y : 0f;
		var dz = point.z < mins.z ? mins.z - point.z : point.z > maxs.z ? point.z - maxs.z : 0f;
		return dx * dx + dy * dy + dz * dz;
	}
}

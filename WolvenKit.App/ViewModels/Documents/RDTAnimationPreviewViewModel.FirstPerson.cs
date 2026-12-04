using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using HelixToolkit.Wpf.SharpDX;
using Media3D = System.Windows.Media.Media3D;
using NMatrix = System.Numerics.Matrix4x4;
using NVector3 = System.Numerics.Vector3;

namespace WolvenKit.App.ViewModels.Documents;

/// <summary>
/// The first-person view: from the eyes, turning with the head, or from the rig's camera bone (fppCamera), at the chosen
/// field of view. Which way is forward is taken from the rest pose, where the character faces the game's +Y (the
/// preview's -Z): so any bone's own axes do. Orbiting is off meanwhile; leaving it puts the orbit camera back where it was.
/// </summary>
public partial class RDTAnimationPreviewViewModel
{
    /// <summary>The camera bone; -1 without one.</summary>
    private int _cameraJoint = -1;

    private int _headJoint = -1;

    private int[] _eyeJoints = [];

    /// <summary>The view from the eyes (the head's turn) rather than from the camera bone.</summary>
    [ObservableProperty] private bool _cameraFromEyes = true;

    /// <summary>Whether both are there to choose from.</summary>
    [ObservableProperty] private bool _hasCameraChoice;

    /// <summary>In front of the eyes' center, meters: out of the head's mesh.</summary>
    private const float EyeOffset = 0.1f;

    /// <summary>The orbit camera while in first person.</summary>
    private (Media3D.Point3D Position, Media3D.Vector3D Look, Media3D.Vector3D Up, double FieldOfView)? _orbitCamera;

    [ObservableProperty] private bool _hasCameraBone;

    [ObservableProperty] private bool _firstPerson;

    /// <summary>Horizontal, in degrees.</summary>
    [ObservableProperty] private double _firstPersonFieldOfView = 80;

    public double[] FieldOfViews { get; } = [60, 70, 80, 90, 100];

    /// <summary>Orbiting, panning and zooming the camera: not in first person.</summary>
    public bool CanOrbit => !FirstPerson;

    /// <summary>The rig's camera bone: fppCamera, else a bone named like a camera.</summary>
    private void FindCameraJoint()
    {
        var names = _joints.Select(j => j.Name ?? "").ToArray();
        _cameraJoint = Array.FindIndex(names, n => n.Equals("fppCamera", StringComparison.OrdinalIgnoreCase));
        if (_cameraJoint < 0)
        {
            _cameraJoint = Array.FindIndex(names, n => n.Contains("camera", StringComparison.OrdinalIgnoreCase));
        }

        _headJoint = Array.FindIndex(names, n => n.Equals("Head", StringComparison.OrdinalIgnoreCase));
        _eyeJoints = [.. names.Select((n, i) => (n, i))
            .Where(e => e.n.Equals("LeftEye", StringComparison.OrdinalIgnoreCase) || e.n.Equals("RightEye", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.i)];

        HasCameraChoice = _cameraJoint >= 0 && _headJoint >= 0;
        HasCameraBone = _cameraJoint >= 0 || _headJoint >= 0;
        if (!HasCameraBone && FirstPerson)
        {
            FirstPerson = false;
        }
    }

    partial void OnFirstPersonChanged(bool value)
    {
        OnPropertyChanged(nameof(CanOrbit));
        if (Camera is not PerspectiveCamera camera)
        {
            return;
        }

        if (value)
        {
            _orbitCamera = (camera.Position, camera.LookDirection, camera.UpDirection, camera.FieldOfView);
            UpdatePose();
        }
        else if (_orbitCamera is { } orbit)
        {
            camera.Position = orbit.Position;
            camera.LookDirection = orbit.Look;
            camera.UpDirection = orbit.Up;
            camera.FieldOfView = orbit.FieldOfView;
            _orbitCamera = null;
        }
    }

    partial void OnFirstPersonFieldOfViewChanged(double value) => UpdatePose();

    partial void OnCameraFromEyesChanged(bool value) => UpdatePose();

    /// <summary>The camera on the eyes or the camera bone, in first person.</summary>
    private void UpdateFirstPersonCamera()
    {
        if (!FirstPerson || Camera is not PerspectiveCamera camera)
        {
            return;
        }

        var fromEyes = _headJoint >= 0 && (CameraFromEyes || _cameraJoint < 0);
        var joint = fromEyes ? _headJoint : _cameraJoint;
        if (joint < 0 || joint >= _world.Length)
        {
            return;
        }

        // forward and up in the bone's own axes, from the rest pose (facing -Z, Y up), then as the bone turns now
        if (!NMatrix.Invert(_joints[joint].WorldMatrix, out var restInverse))
        {
            return;
        }

        var bone = _world[joint];
        var forward = NVector3.TransformNormal(NVector3.TransformNormal(-NVector3.UnitZ, restInverse), bone);
        var up = NVector3.TransformNormal(NVector3.TransformNormal(NVector3.UnitY, restInverse), bone);
        if (forward.LengthSquared() < 1e-8f || up.LengthSquared() < 1e-8f)
        {
            return;
        }

        forward = NVector3.Normalize(forward);
        up = NVector3.Normalize(up);

        var position = bone.Translation;
        if (fromEyes)
        {
            var eyes = _eyeJoints.Where(e => e < _world.Length).ToArray();
            position = eyes.Length > 0
                ? eyes.Aggregate(NVector3.Zero, (sum, e) => sum + _world[e].Translation) / eyes.Length
                : position + (up * 0.08f);
            position += forward * EyeOffset;
        }

        camera.Position = new Media3D.Point3D(position.X, position.Y, position.Z);
        camera.LookDirection = new Media3D.Vector3D(forward.X, forward.Y, forward.Z);
        camera.UpDirection = new Media3D.Vector3D(up.X, up.Y, up.Z);
        camera.FieldOfView = FirstPersonFieldOfView;
    }
}

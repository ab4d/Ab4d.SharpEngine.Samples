using Ab4d.SharpEngine.Common;
using Ab4d.SharpEngine.Core;
using Ab4d.SharpEngine.Meshes;
using Ab4d.SharpEngine.SceneNodes;
using System.Numerics;

namespace Ab4d.SharpEngine.Samples.Common.AdvancedModels;

public class InstancedMeshNodeSample : CommonSample
{
    public override string Title => "Mesh instancing with InstancedMeshNode";
    public override string Subtitle => "Very efficient rendering of the same mesh where each mesh instance can have its own offset, scale and rotation (WorldMatrix) and its own color.";

    private InstancedMeshNode? _instancedMeshNode;
    private Color4[]? _originalColors;
    private WorldColorInstanceData[]? _instancesData;
    private StandardMesh? _sphereMesh;
    private StandardMesh? _pyramidMesh;
    private StandardMesh? _planeMesh;
    private StandardMesh? _teapotMesh;
    private GpuImage? _treeGpuImage;
    private ICommonSampleUIElement? _totalTrianglesLabel;
    private ICommonSampleUIElement? _totalPositionsLabel;
    private bool _useTransparency;
    private bool _isUsingTexture;
    
    private ICommonSampleUIElement? _singleColorCheckBox;

    public InstancedMeshNodeSample(ICommonSamplesContext context)
        : base(context)
    {
    }

    protected override async Task OnCreateSceneAsync(Scene scene)
    {
        _sphereMesh = Meshes.MeshFactory.CreateSphereMesh(new Vector3(0, 0, 0), 5, 30);

        _instancedMeshNode = new InstancedMeshNode("InstancedMeshNode");
        _instancedMeshNode.Mesh = _sphereMesh;

        _instancesData = CreateInstancesData(center: new Vector3(0, 0, 0), 
                                             size: new Vector3(400, 400, 400), 
                                             modelScaleFactor: (float)1, 
                                             xCount: 20, yCount: 20, zCount: 20, 
                                             useTransparency: _useTransparency);

        _originalColors = _instancesData.Select(d => d.DiffuseColor).ToArray();

        _instancedMeshNode.SetInstancesData(_instancesData);

        // Calling SetInstancesData  uploads the instancesData buffer on the UI thread.
        // If you want to upload that in the background thread, you can use the following code
        // (you need to wait until you have a VulkanDevice)
        //
        //#if VULKAN // This is supported only for Vulkan
        //var instancesDataBuffer = await gpuDevice.CreateBufferAsync(_instancesData, BufferUsageFlags.VertexBuffer, name: "AsyncInstancesDataBuffer");
        //_instancedMeshNode.SetCustomInstancesDataBuffer(_instancesData, instancesDataBuffer, boundingBox); // If you know the boundingBox, then use it to prevent the code from calculating it
        ////_instancedMeshNode.SetCustomInstancesDataBuffer(_instancesData, instancesDataBuffer); // Bounding box is calculated by InstancedMeshNode

        //// If you want to use a callback instead of await, you can use:
        //var instancesDataBuffer = gpuDevice.CreateBuffer<WorldColorInstanceData>(_instancesData.Length, BufferUsageFlags.VertexBuffer, isDeviceLocal: true, name: "AsyncInstancesDataBuffer");
        //instancesDataBuffer.WriteToBufferAsync(_instancesData, (gpuBuffer) =>
        //{
        //    _instancedMeshNode.SetCustomInstancesDataBuffer(_instancesData, gpuBuffer);
        //});
        //#endif

        scene.RootNode.Add(_instancedMeshNode);

        if (targetPositionCamera != null)
        {
            targetPositionCamera.Heading = 90;
            targetPositionCamera.ShowCameraLight = ShowCameraLightType.Always;
        }


        _teapotMesh = await GetCommonMeshAsync(scene, CommonMeshes.Teapot, finalSize: new Vector3(20, 20, 20));
    }

    public static WorldColorInstanceData[] CreateInstancesData(Vector3 center, Vector3 size, float modelScaleFactor, int xCount, int yCount, int zCount, bool useTransparency)
    {
        var instancedData = new WorldColorInstanceData[xCount * yCount * zCount];

        float xStep = xCount <= 1 ? 0 : (float)(size.X / (xCount - 1));
        float yStep = yCount <= 1 ? 0 : (float)(size.Y / (yCount - 1));
        float zStep = zCount <= 1 ? 0 : (float)(size.Z / (zCount - 1));

        float alphaFactor = 1.0f / instancedData.Length;

        int i = 0;
        for (int z = 0; z < zCount; z++)
        {
            float zPos = (float)(center.Z - (size.Z / 2.0) + (z * zStep));
            float zPercent = (float)z / (float)zCount;

            for (int y = 0; y < yCount; y++)
            {
                float yPos = (float)(center.Y - (size.Y / 2.0) + (y * yStep));
                float yPercent = (float)y / (float)yCount;

                for (int x = 0; x < xCount; x++)
                {
                    float xPos = (float)(center.X - (size.X / 2.0) + (x * xStep));

                    instancedData[i].World = new Matrix4x4(modelScaleFactor, 0, 0, 0,
                                                           0, modelScaleFactor, 0, 0,
                                                           0, 0, modelScaleFactor, 0,
                                                           xPos, yPos, zPos, 1);

                    float alpha = useTransparency ? alphaFactor * i : 1;
                    instancedData[i].DiffuseColor = new Color4(red: 0.3f + ((float)x / (float)xCount) * 0.7f,
                                                               green: 0.3f + yPercent * 0.7f,
                                                               blue: 0.3f + zPercent * 0.7f,
                                                               alpha: alpha);

                    i++;
                }
            }
        }

        return instancedData;
    }

    private void ChangeMesh(int selectedIndex)
    {
        if (_instancedMeshNode == null || _instancesData == null || Scene == null)
            return;
        
        _instancedMeshNode.SetDiffuseTexture(null); // disable texture if it was set before
        _isUsingTexture = false;
        
        if (selectedIndex == 0)
        {
            _pyramidMesh ??= MeshFactory.CreatePyramidMesh(new Vector3(0, 0, 0), new Vector3(10, 10, 10));
            _instancedMeshNode.Mesh = _pyramidMesh;
        }
        else if (selectedIndex == 1)
        {
            _instancedMeshNode.Mesh = _sphereMesh;
        }
        else if (selectedIndex == 2)
        {
            if (_teapotMesh != null) // we assume that until the user managed to click on the "Teapot", it was already loaded in the background (from the OnCreateSceneAsync)
                _instancedMeshNode.Mesh = _teapotMesh; 
        }
        else if (selectedIndex == 3)
        {
            _planeMesh ??= MeshFactory.CreatePlaneMesh(centerPosition: new Vector3(0, 0, 0), 
                                                       planeNormal: new Vector3(-1, 0, 0), 
                                                       planeHeightDirection: new Vector3(0, 1, 0), 
                                                       width: 10, 
                                                       height: 10, 
                                                       widthSegments: 1, 
                                                       heightSegments: 1);

            _instancedMeshNode.Mesh = _planeMesh;

            if (_treeGpuImage != null)
            {
                _instancedMeshNode.SetDiffuseTexture(_treeGpuImage, CommonSamplerTypes.Mirror, alphaClipThreshold: 0.5f); // Mirror and 0.5f are also the default values
            }
            else
            {
                if (Scene != null)
                {
                    base.GetCommonTexture(Scene, CommonTextures.Tree, gpuImage =>
                    {
                        if (this.IsDisposed)
                            return; // Sample already unloaded

                        _instancedMeshNode.SetDiffuseTexture(gpuImage, CommonSamplerTypes.Mirror, alphaClipThreshold: 0.5f); // Mirror and 0.5f are also the default values
                        _treeGpuImage = gpuImage;
                    });
                }
            }

            // Other overloads of SetDiffuseTexture:
            //_instancedMeshNode.SetDiffuseTexture(_treeGpuImage, colorMask: Colors.Red, CommonSamplerTypes.Mirror, alphaClipThreshold: 0.5f); // Set color mask
            //_instancedMeshNode.SetDiffuseTexture(_treeGpuImage, colorMask: Colors.Red, gpuSampler, alphaClipThreshold: 0.5f);                // use custom gpuSampler
            //_instancedMeshNode.SetDiffuseTexture(_treeGpuImage, colorMask: Colors.Red, gpuSampler, alphaClipThreshold: 0.5f);                // use custom gpuSampler with color mask

            _isUsingTexture = true;
            

            if (targetPositionCamera != null)
            {
                var normalizedHeading = Utilities.CameraUtils.NormalizeAngleTo360(targetPositionCamera.Heading);

                // If camera is looking from the back (heading > 180), then set Heading to 90 so that the camera is looking from the front.
                // This prevents that user would see empty scene (showing only back faces of the plane).
                if (normalizedHeading > 180)
                    targetPositionCamera.Heading = 90; 
            }
        }
        
        _singleColorCheckBox?.SetValue(_isUsingTexture); // Check "Use single color" when showing texture; uncheck for others to see nice color gradient

        UpdateStatistics();
    }

    private void RecreateInstancesData(int selectedIndex)
    {
        if (_instancedMeshNode == null)
            return;

        int yInstancesCount;
        if (selectedIndex > 3)
            yInstancesCount = 2000;
        else
            yInstancesCount = (int)Math.Pow(2, selectedIndex) * 5;

        _instancesData = CreateInstancesData(new Vector3(0, 0, 0), new Vector3(400, 400, 400), (float)1, 20, yInstancesCount, 20, useTransparency: _useTransparency);
        //var instancesData = CreateSimpleInstancedData();

        _originalColors = _instancesData.Select(d => d.DiffuseColor).ToArray();

        _instancedMeshNode.SetInstancesData(_instancesData);
        UpdateStatistics();
    }

    private void ChangeInstancesCount(bool isChecked)
    {
        if (_instancesData == null || _instancedMeshNode == null)
            return;

        if (isChecked)
            _instancedMeshNode.InstancesCount = _instancesData.Length / 2;
        else
            _instancedMeshNode.InstancesCount = _instancesData.Length;

        UpdateStatistics();
    }

    private void ChangeStartInstanceIndex(bool isChecked)
    {
        if (_instancesData == null || _instancedMeshNode == null)
            return;

        if (isChecked)
            _instancedMeshNode.StartInstanceIndex = (int)(_instancesData.Length * 0.25);
        else
            _instancedMeshNode.StartInstanceIndex = 0;

        UpdateStatistics();
    }
    
    private void ChangeColor()
    {
        var instancesData = _instancesData;

        if (instancesData == null || _instancedMeshNode == null)
            return;

        // Invert colors for the first half of instances
        int count = (int)(instancesData.Length * 0.5f);
        for (int i = 0; i < count; i++)
        {
            instancesData[i].DiffuseColor = new Color4(1 - instancesData[i].DiffuseColor.Red, 
                                                       1 - instancesData[i].DiffuseColor.Green, 
                                                       1 - instancesData[i].DiffuseColor.Blue, 
                                                       instancesData[i].DiffuseColor.Alpha);
        }

        _instancedMeshNode.UpdateInstancesData(updateBoundingBox: true);
    }
    
    private void ChangeScale(bool isChecked)
    {
        var instancesData = _instancesData;

        if (instancesData == null || _instancedMeshNode == null)
            return;

        float scale = isChecked ? 5 : 1;

        int count = Math.Min(100, instancesData.Length);
        for (int i = 0; i < count; i++)
        {
            // M11, M22 and M33 value in WorldMatrix define the ScaleX, ScaleY and ScaleZ of the transformation
            instancesData[i].World.M11 = scale;
            instancesData[i].World.M22 = scale;
            instancesData[i].World.M33 = scale;
        }

        _instancedMeshNode.UpdateInstancesData(updateBoundingBox: true);
    }
    
    private void ChangeTranslation(bool isChecked)
    {
        var instancesData = _instancesData;

        if (instancesData == null || _instancedMeshNode == null)
            return;

        float yOffset = isChecked ? 100 : -100;

        int count = Math.Min(100, instancesData.Length);
        for (int i = 0; i < count; i++)
        {
            // M41, M42 and M43 value in WorldMatrix define the OffsetX, OffsetY and OffsetZ of the transformation
            //instancesData[i].World.M41 += xOffset;
            //instancesData[i].World.M42 += yOffset;
            instancesData[i].World.M43 -= yOffset;
        }

        _instancedMeshNode.UpdateInstancesData(updateBoundingBox: true);
    }
    
    private void ShowHideMiddleThird(bool isChecked)
    {
        var instancesData = _instancesData;

        if (instancesData == null || _instancedMeshNode == null)
            return;

        int startIndex = (int)(instancesData.Length * 0.3);
        int endIndex = (int)(instancesData.Length * 0.6);

        // To hide (discard) rendering of specific mesh, set its Alpha color to 0
        for (int i = startIndex; i < endIndex; i++)
        {
            instancesData[i].DiffuseColor = new Color4(instancesData[i].DiffuseColor.Red,
                                                       instancesData[i].DiffuseColor.Green,
                                                       instancesData[i].DiffuseColor.Blue,
                                                       alpha: isChecked ? 0 : 1);

        }

        // After data in instancesData array are changed, we need to call UpdateInstancesData 
        // to save the new value in GPU Buffer
        _instancedMeshNode.UpdateInstancesData(updateBoundingBox: false);
    }

    public void ChangeUseSingleObjectColor(bool isChecked)
    {
        if (_instancedMeshNode == null)
            return;

        if (isChecked)
        {
            Color4 baseColor = _isUsingTexture ? Colors.White : Colors.Orange;

            if (_instancedMeshNode.UseAlphaBlend)
            {
                baseColor = baseColor.SetAlpha(0.5f);
                baseColor.Premultiply(); // alpha-premultiply the color (we need to do that because we set instancedMeshNode.IsPreMultipliedAlphaColor to true in ChangeTransparency)
            }

            // all instances will be rendered by the baseColor
            _instancedMeshNode.UseSingleObjectColor(baseColor); 
        }
        else
        {
            _instancedMeshNode.UseInstanceObjectColor(); // To disabled single color rendering, call UseInstanceObjectColor
        }
    }

    private void ChangeTransparency(bool useTransparency)
    {
        _useTransparency = useTransparency;

        if (_instancedMeshNode == null || _instancesData == null || _originalColors == null)
            return;

        // When using transparent colors (Alpha < 1), we need to enable alpha-blending
        _instancedMeshNode.UseAlphaBlend = useTransparency;
        _instancedMeshNode.IsPreMultipliedAlphaColor = true;

        // By default, the instance colors and color set in UseSingleObjectColor method are not alpha pre-multiplied.
        // But if we want to use alpha pre-multiplied colors, then we can set IsPreMultipliedAlphaColor to true.
        //_instancedMeshNode.IsPreMultipliedAlphaColor = false;

        if (_instancedMeshNode.IsUsingSingleObjectColor)
        {
            Color4 baseColor = _isUsingTexture ? Colors.White : Colors.Orange;
            
            if (useTransparency)
                _instancedMeshNode.UseSingleObjectColor(baseColor.SetAlpha(0.5f));
            else
                _instancedMeshNode.UseSingleObjectColor(baseColor);

            // When no transparency is used then restore original colors event if IsUsingSingleObjectColor is true.
            // This way the colors are correct if used set IsUsingSingleObjectColor back to false.
            if (!useTransparency)
            {
                for (int i = 0; i < _instancesData.Length; i++)
                    _instancesData[i].DiffuseColor = _originalColors[i];

                _instancedMeshNode.UpdateInstancesData(updateBoundingBox: false);
            }
        }
        else
        {
            float factor = 1.0f / _instancesData.Length;

            if (useTransparency)
            {
                if (_isUsingTexture)
                {
                    // adjust factor so that alpha values are defined in range from 0.5 to 1.
                    // This is required because alpha clip threshold is set to 0.5 and all alpha values below 0.5 are discarded.
                    factor /= 2; 
                    
                    // When rendering texture, then use White color with changed alpha color
                    for (int i = 0; i < _instancesData.Length; i++)
                    {
                        var alpha = 0.5f + i * factor;
                        //_instancesData[i].DiffuseColor = new Color4(1, 1, 1, alpha: 0.5f + i * factor); // non alpha premultiplied
                        _instancesData[i].DiffuseColor = new Color4(alpha, alpha, alpha, alpha); // alpha premultiplied
                    }
                }
                else
                {
                    // Alpha color value is changed based on the index
                    for (int i = 0; i < _instancesData.Length; i++)
                    {
                        var alpha = i * factor;
                        // non alpha premultiplied:
                        //_instancesData[i].DiffuseColor = new Color4(_instancesData[i].DiffuseColor.Red,
                        //                                            _instancesData[i].DiffuseColor.Green,
                        //                                            _instancesData[i].DiffuseColor.Blue,
                        //                                            alpha: alpha);
                        
                        // alpha premultiplied:
                        _instancesData[i].DiffuseColor = new Color4(alpha * _originalColors[i].Red,
                                                                    alpha * _originalColors[i].Green,
                                                                    alpha * _originalColors[i].Blue,
                                                                    alpha: alpha);
                    }
                }
            }
            else
            {
                // No transparency - restore original colors
                for (int i = 0; i < _instancesData.Length; i++)
                    _instancesData[i].DiffuseColor = _originalColors[i];
            }

            _instancedMeshNode.UpdateInstancesData(updateBoundingBox: false);
        }
    }

    private string GetTotalPositionsText()
    {
        if (_instancedMeshNode == null || _instancedMeshNode.Mesh == null || _instancesData == null)
            return "";

        return $"{_instancedMeshNode.Mesh.VertexCount:#,##0} * {_instancesData.Length:#,##0} = {_instancedMeshNode.Mesh.VertexCount * _instancesData.Length:#,##0}";
    }
    
    private string GetTotalTrianglesText()
    {
        if (_instancedMeshNode == null || _instancedMeshNode.Mesh == null || _instancesData == null)
            return "";

        int trianglesCount = (int)(_instancedMeshNode.Mesh.IndexCount / 3);
        return $"{trianglesCount:#,##0} * {_instancesData.Length:#,##0} = {trianglesCount * _instancesData.Length:#,##0}";
    }

    private void UpdateStatistics()
    {
        _totalTrianglesLabel?.UpdateValue();
        _totalPositionsLabel?.UpdateValue();
    }

    protected override void OnCreateUI(ICommonSampleUIProvider ui)
    {
        ui.CreateStackPanel(PositionTypes.Bottom | PositionTypes.Right);

        ui.CreateLabel("Mesh:");
        ui.CreateRadioButtons(new string[]
        {
            "Pyramid (6 triangles)", 
            "Sphere (1,740 triangles)", 
            "Teapot (4,096 triangles)",
            "Plane with texture (2 triangles)",
        }, (selectedIndex, selectedText) => ChangeMesh(selectedIndex), selectedItemIndex: 1);

        ui.AddSeparator();

        ui.CreateLabel("Instances count:");
        ui.CreateComboBox(new string[] { "2000 (20 x 5 x 20)", "4000 (20 x 10 x 20)", "8000 (20 x 20 x 20)", "16000 (20 x 40 x 20)", "800.000 (20 x 2000 x 20)" },
            (selectedIndex, selectedText) => RecreateInstancesData(selectedIndex),
            selectedItemIndex: 2);

        ui.AddSeparator();
        ui.AddSeparator();

        ui.CreateLabel("Total triangles:");
        _totalTrianglesLabel = ui.CreateKeyValueLabel("", () => GetTotalTrianglesText());
        
        ui.AddSeparator();

        ui.CreateLabel("Total positions:");
        _totalPositionsLabel = ui.CreateKeyValueLabel("", () => GetTotalPositionsText());

        ui.AddSeparator();
        ui.AddSeparator();

        ui.CreateCheckBox("Change color", false, isChecked => ChangeColor());
        ui.CreateCheckBox("Hide middle third meshes", false, isChecked => ShowHideMiddleThird(isChecked));
        ui.CreateCheckBox("Scale first 100 meshes", false, isChecked => ChangeScale(isChecked));
        ui.CreateCheckBox("Translate first 100 meshes", false, isChecked => ChangeTranslation(isChecked));


        ui.AddSeparator();

        ui.CreateCheckBox("Change start index", false, isChecked => ChangeStartInstanceIndex(isChecked));
        ui.CreateCheckBox("Change instances count", false, isChecked => ChangeInstancesCount(isChecked));


        ui.AddSeparator();

        ui.CreateCheckBox("Use transparent colors", false, isChecked => ChangeTransparency(isChecked));
        _singleColorCheckBox = ui.CreateCheckBox("Use single color (?): By calling UseSingleObjectColor method, it is possible to render all meshes with single color and not the color that is defined in InstancesData", false, isChecked => ChangeUseSingleObjectColor(isChecked));
        ui.CreateCheckBox("Use solid color material (?): When IsSolidColorMaterial is true, then no shading is applied to materials", false, isChecked =>
        {
            if (_instancedMeshNode != null)
                _instancedMeshNode.IsSolidColorMaterial = isChecked;
        });
        ui.CreateCheckBox("IsTwoSided (?):When checked than both front and back side of the mesh will be render.\nTo test this set the mesh to 'Plane with texture' to see back side of the mesh.", false, isChecked => {
            if (_instancedMeshNode != null)
                _instancedMeshNode.IsTwoSided = isChecked;
        });        
        ui.CreateCheckBox("Render only back-face materials", false, isChecked => {
            if (_instancedMeshNode != null)
                _instancedMeshNode.IsBackFaceMaterial = isChecked;
        });
    }
}
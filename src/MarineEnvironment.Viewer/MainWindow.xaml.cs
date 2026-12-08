using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using MarineEnvironment.Models;

namespace MarineEnvironment.Viewer
{
    public partial class MainWindow : Window
    {
        /// <summary>
        /// MarineEnvironment.dll의 주요 기능을 호출하는 진입점입니다.
        /// Viewer 종료 시 <see cref="MarineEnvironmentManager.Dispose"/>를 호출하여
        /// 데이터소스 및 네이티브 리소스를 정리합니다.
        /// </summary>
        private readonly MarineEnvironmentManager _manager = new MarineEnvironmentManager();
        private GridResult? _currentGrid;
        private SeabedGradeGridResult? _currentSeabedGradeResult;
        private SourceState? _selectedSource;
        private double _zoom=1.0,_panX,_panY; private bool _isPanning,_dragMoved; private Point _panStart,_panOrigin;
        private const double MinZoom=1.0,MaxZoom=32.0,ZoomStep=1.25;
        /// <summary>
        /// Viewer를 초기화하고 창 종료 시 MarineEnvironment 관리자를 해제하도록 등록합니다.
        /// </summary>
        public MainWindow(){InitializeComponent();QueryDatePicker.SelectedDate=DateTime.Today;Closed+=(_,_)=>_manager.Dispose();}
        private void BrowseConfig_Click(object s,RoutedEventArgs e){var d=new OpenFileDialog{Filter="MarineEnvironment config (*.json)|*.json|All files (*.*)|*.*",CheckFileExists=true};if(d.ShowDialog(this)==true)ConfigPathTextBox.Text=d.FileName;}
        /// <summary>
        /// 선택한 marineenvironment.json을 MarineEnvironment.dll에 전달하여 환경 DB를 초기화합니다.
        /// 설정 파일의 활성화된 source별 경로를 로딩하고, 초기화 결과의 source 상태를 Viewer에 표시합니다.
        /// </summary>
        /// <param name="s">이벤트를 발생시킨 UI 객체입니다.</param>
        /// <param name="e">버튼 클릭 이벤트 정보입니다.</param>
        private void LoadConfig_Click(object s,RoutedEventArgs e){try{var p=ConfigPathTextBox.Text.Trim();if(string.IsNullOrWhiteSpace(p)){MessageBox.Show(this,"Select marineenvironment.json first.");return;}var r=_manager.Initialize(p);SourceListBox.ItemsSource=r.Sources;SourceListBox.SelectedItem=r.Sources.FirstOrDefault(x=>x.Status==SourceStatus.Ready)??r.Sources.FirstOrDefault();RefreshAnalysisSources(r.Sources);StatusText.Text=$"Configuration loaded. {r.Sources.Count} source(s), {r.Sources.Count(x=>x.Status==SourceStatus.Ready)} READY.";}catch(Exception ex){MessageBox.Show(this,ex.Message,"Configuration error",MessageBoxButton.OK,MessageBoxImage.Error);}}
        private void SourceListBox_SelectionChanged(object s,SelectionChangedEventArgs e){_selectedSource=SourceListBox.SelectedItem as SourceState;if(_selectedSource==null){SelectedSourceStatusText.Text="";return;}var pointCloud=!string.IsNullOrWhiteSpace(_selectedSource.Message)&&(_selectedSource.Message.IndexOf("daily vector points",StringComparison.OrdinalIgnoreCase)>=0||_selectedSource.Message.IndexOf("paired bathymetry points",StringComparison.OrdinalIgnoreCase)>=0);var resolutionNote=_selectedSource.Type==EnvironmentType.Seabed?"\nResolution: vector polygons; Width/Height controls display rasterization.":pointCloud?"\nResolution: irregular source points; Width/Height controls display rasterization.":"\nResolution: Source Native is the default render mode for gridded sources.";SelectedSourceStatusText.Text=$"{_selectedSource.Type} / {_selectedSource.Status}"+(string.IsNullOrWhiteSpace(_selectedSource.Message)?"":$"\n{_selectedSource.Message}")+resolutionNote;}
        /// <summary>
        /// 선택한 데이터소스에 대해 영역 단위 Grid 조회를 수행하고 결과를 지도에 렌더링합니다.
        /// 실제 DLL 호출은 <see cref="MarineEnvironmentManager.QueryGrid(string, GridQuery)"/>를 사용합니다.
        /// </summary>
        /// <param name="s">이벤트를 발생시킨 UI 객체입니다.</param>
        /// <param name="e">버튼 클릭 이벤트 정보입니다.</param>
        private async void Render_Click(object s,RoutedEventArgs e){if(_selectedSource==null||_selectedSource.Status!=SourceStatus.Ready){MessageBox.Show(this,"Select a READY source first.");return;}if(!TryReadDouble(MinLatTextBox,out var a)||!TryReadDouble(MaxLatTextBox,out var b)||!TryReadDouble(MinLonTextBox,out var c)||!TryReadDouble(MaxLonTextBox,out var d)||!TryReadInt(GridWidthTextBox,out var w)||!TryReadInt(GridHeightTextBox,out var h)){MessageBox.Show(this,"Check view bounds and custom/display raster size.");return;}double? depth=null;if(!string.IsNullOrWhiteSpace(DepthTextBox.Text)){if(!TryReadDouble(DepthTextBox,out var dp)){MessageBox.Show(this,"Depth must be numeric or blank.");return;}depth=dp;}var resolutionMode=RenderResolutionComboBox.SelectedIndex==0?GridResolutionMode.SourceNative:GridResolutionMode.Custom;var q=new GridQuery{MinLatitude=a,MaxLatitude=b,MinLongitude=c,MaxLongitude=d,Depth=depth,DateTime=GetSelectedQueryDate(),Width=w,Height=h,ResolutionMode=resolutionMode};try{RenderButton.IsEnabled=false;Mouse.OverrideCursor=Cursors.Wait;var g=await Task.Run(()=>_manager.QueryGrid(_selectedSource.Id,q));if(g.Width<1||g.Height<1)throw new InvalidOperationException("The requested view does not intersect any renderable source cells.");_currentSeabedGradeResult=null;GradeGridCanvas.Children.Clear();ResetSeabedGradeAreaForNewMap();_currentGrid=g;MapImage.Source=CreateBitmap(g);DrawCurrentVectors(g);EmptyMapText.Visibility=Visibility.Collapsed;MapTitleText.Text=$"{g.SourceId} / {g.Type}";RangeText.Text=g.Type==EnvironmentType.Seabed?(string.Equals(TryGetMetadataString(g,"classificationScheme"),"KoreaDeposit",StringComparison.Ordinal)?"Korea deposit / project classification colors":"SHOM categorical sediment / official legend colors"):!g.Minimum.HasValue||!g.Maximum.HasValue?"No valid values":$"Min {FormatValue(g.Minimum)} | Max {FormatValue(g.Maximum)} {g.Unit}";ResolutionText.Text=BuildResolutionText(g,resolutionMode);PointResultsPanel.Visibility=Visibility.Collapsed;ResetMapTransform();ScaleBarPanel.Visibility=Visibility.Visible;UpdateScaleBar();StatusText.Text=$"Rendered {g.Width} x {g.Height} samples ({EffectiveResolutionMode(g,resolutionMode)}) for {q.DateTime:yyyy-MM-dd}.";}catch(Exception ex){MessageBox.Show(this,ex.ToString(),"Render error",MessageBoxButton.OK,MessageBoxImage.Error);}finally{Mouse.OverrideCursor=null;RenderButton.IsEnabled=true;}}
        private void SeabedGradeGridMode_SelectionChanged(object s, SelectionChangedEventArgs e)
        {
            if (SeabedGradeColumnsTextBox == null || SeabedGradeRowsTextBox == null || SeabedGradeCellSizeTextBox == null)
                return;
            var byCount = SeabedGradeGridModeComboBox.SelectedIndex == 0;
            SeabedGradeColumnsTextBox.IsEnabled = byCount;
            SeabedGradeRowsTextBox.IsEnabled = byCount;
            SeabedGradeCellSizeTextBox.IsEnabled = !byCount;
        }

        /// <summary>
        /// 선택 영역을 지정된 격자 조건으로 분할하여 해저등급 Grid를 산출합니다.
        /// 해저저질 source는 marineenvironment.json의 priority 순서에 따라 적용되며,
        /// 산출 결과의 각 셀에는 등급, source, 저질/매몰률 등 임무계획에 활용할 정보를 포함합니다.
        /// 실제 DLL 호출은 <see cref="MarineEnvironmentManager.QuerySeabedGradeGrid(SeabedGradeGridQuery)"/>를 사용합니다.
        /// </summary>
        /// <param name="s">이벤트를 발생시킨 UI 객체입니다.</param>
        /// <param name="e">버튼 클릭 이벤트 정보입니다.</param>
        private async void CalculateSeabedGrade_Click(object s, RoutedEventArgs e)
        {
            if (_currentGrid == null)
            {
                MessageBox.Show(this, "Render a source first, then select the seabed-grade analysis area on the map.");
                return;
            }

            if (!TryReadSeabedGradeBounds(out var minLat, out var maxLat, out var minLon, out var maxLon))
            {
                MessageBox.Show(this, "Select an analysis area on the map, or enter valid Seabed Grade Min/Max coordinates.");
                return;
            }

            var mode = SeabedGradeGridModeComboBox.SelectedIndex == 0
                ? SeabedGradeGridMode.CellCount
                : SeabedGradeGridMode.CellSizeKilometers;
            var columns = 20;
            var rows = 10;
            var cellSizeKm = 5.0;
            if (mode == SeabedGradeGridMode.CellCount)
            {
                if (!TryReadInt(SeabedGradeColumnsTextBox, out columns)
                    || !TryReadInt(SeabedGradeRowsTextBox, out rows))
                {
                    MessageBox.Show(this, "Columns and Rows must be positive integers.");
                    return;
                }
            }
            else if (!TryReadDouble(SeabedGradeCellSizeTextBox, out cellSizeKm) || cellSizeKm <= 0)
            {
                MessageBox.Show(this, "Cell Size must be a positive number in kilometers.");
                return;
            }

            var terrain = SeabedTerrainComboBox.SelectedIndex switch
            {
                1 => SeabedTerrain.Normal,
                2 => SeabedTerrain.Rough,
                _ => SeabedTerrain.Flat
            };
            var density = Math.Max(1, ContactDensityComboBox.SelectedIndex + 1);

            var query = new SeabedGradeGridQuery
            {
                MinLatitude = minLat,
                MaxLatitude = maxLat,
                MinLongitude = minLon,
                MaxLongitude = maxLon,
                GridMode = mode,
                Columns = columns,
                Rows = rows,
                CellSizeKilometers = cellSizeKm,
                ContactDensity = density,
                Terrain = terrain,
                TerrainSourceId = GetSelectedSourceId(TerrainSourceComboBox),
                CellOverrides = _seabedGradeCellOverrides.Values.ToArray(),
                DateTime = GetSelectedQueryDate()
            };

            try
            {
                CalculateSeabedGradeButton.IsEnabled = false;
                Mouse.OverrideCursor = Cursors.Wait;
                var result = await Task.Run(() => _manager.QuerySeabedGradeGrid(query));

                _currentSeabedGradeResult = result;
                DrawSeabedGradeOverlay(result);
                DrawSeabedGradeSelection();
                EmptyMapText.Visibility = Visibility.Collapsed;
                MapTitleText.Text = $"{_currentGrid.SourceId} / {_currentGrid.Type} + Seabed Grade";
                RangeText.Text = $"Selected area grade cells {result.GradeCount} | NoData {result.NoDataCount} | Overrides {result.OverrideCellCount} | Density fallback {result.ContactDensity} | Terrain {(string.IsNullOrWhiteSpace(result.TerrainSourceId) ? result.Terrain.ToString() : result.TerrainSourceId)}";
                ResolutionText.Text = result.GridMode == SeabedGradeGridMode.CellCount
                    ? $"Selected area {result.MinLatitude:0.#####}..{result.MaxLatitude:0.#####}, {result.MinLongitude:0.#####}..{result.MaxLongitude:0.#####} | Analysis cells {result.Columns} x {result.Rows} | source fallback by config priority"
                    : $"Selected area | Requested cell size {result.RequestedCellSizeKilometers:0.###} km → {result.Columns} x {result.Rows} | source fallback by config priority";
                PointResultsPanel.Visibility = Visibility.Collapsed;
                StatusText.Text = $"Calculated seabed grade inside the selected area: {result.GradeCount} grade cell(s), {result.NoDataCount} NoData, {result.OverrideCellCount} override cell(s).";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.ToString(), "Seabed grade error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
                CalculateSeabedGradeButton.IsEnabled = true;
            }
        }

        private void DrawSeabedGradeGridLines(SeabedGradeGridResult result)
        {
            DrawSeabedGradeOverlay(result);
        }

        private void ZoomIn_Click(object s,RoutedEventArgs e)=>ZoomAt(new Point(MapViewport.ActualWidth/2,MapViewport.ActualHeight/2),ZoomStep); private void ZoomOut_Click(object s,RoutedEventArgs e)=>ZoomAt(new Point(MapViewport.ActualWidth/2,MapViewport.ActualHeight/2),1/ZoomStep); private void ResetZoom_Click(object s,RoutedEventArgs e)=>ResetMapTransform();
        private void MapViewport_MouseWheel(object s,MouseWheelEventArgs e){if(_currentGrid==null)return;ZoomAt(e.GetPosition(MapViewport),e.Delta>0?ZoomStep:1/ZoomStep);e.Handled=true;}
        private void MapViewport_MouseLeftButtonDown(object s, MouseButtonEventArgs e)
        {
            if (_currentGrid == null) return;
            var p = e.GetPosition(MapViewport);
            if (BeginSeabedGradeAreaSelection(p))
            {
                MapViewport.CaptureMouse();
                e.Handled = true;
                return;
            }

            _isPanning = true;
            _dragMoved = false;
            _panStart = p;
            _panOrigin = new Point(_panX, _panY);
            MapViewport.CaptureMouse();
            MapViewport.Cursor = Cursors.SizeAll;
            e.Handled = true;
        }

        private async void MapViewport_MouseLeftButtonUp(object s, MouseButtonEventArgs e)
        {
            var p = e.GetPosition(MapViewport);
            if (CompleteSeabedGradeAreaSelection(p))
            {
                if (MapViewport.IsMouseCaptured)
                    MapViewport.ReleaseMouseCapture();
                MapViewport.Cursor = Cursors.Arrow;
                e.Handled = true;
                return;
            }

            if (!_isPanning) return;
            _isPanning = false;
            MapViewport.ReleaseMouseCapture();
            MapViewport.Cursor = Cursors.Arrow;
            if (!_dragMoved)
                await QueryAllSourcesAtViewportPosition(p);
            e.Handled = true;
        }

        private void MapViewport_MouseMove(object s, MouseEventArgs e)
        {
            if (_currentGrid == null) return;
            var p = e.GetPosition(MapViewport);

            if (UpdateSeabedGradeAreaSelection(p, e.LeftButton))
                return;

            if (_isPanning && e.LeftButton == MouseButtonState.Pressed)
            {
                var delta = p - _panStart;
                if (Math.Abs(delta.X) > 2 || Math.Abs(delta.Y) > 2) _dragMoved = true;
                _panX = _panOrigin.X + delta.X;
                _panY = _panOrigin.Y + delta.Y;
                ClampPan();
                ApplyMapTransform();
                return;
            }

            if (TryGetRasterCellFromViewport(p, out var r, out var c))
            {
                var latitude = _currentGrid.Latitudes[r];
                var longitude = _currentGrid.Longitudes[c];
                if (TryViewportToGeo(p, out var exactLat, out var exactLon)
                    && TryGetSeabedGradeCellAtGeo(exactLat, exactLon, out var gradeCell))
                {
                    var source = gradeCell.HasGrade
                        ? $"{gradeCell.SourceId} P{gradeCell.SourcePriority}"
                        : "NoData";
                    CursorInfoText.Text =
                        $"Lat: {exactLat:0.#####} Lon: {exactLon:0.#####} Grade: {gradeCell.Grade ?? "NoData"} | {source}";
                    return;
                }

                var label = _currentGrid.GetLabel(r, c);
                var direction = _currentGrid.GetDirection(r, c);
                var vector = direction.HasValue ? $" @ {direction.Value:0.#}°" : string.Empty;
                var value = label ?? ($"{FormatValue(_currentGrid.GetValue(r, c))} {_currentGrid.Unit}{vector}".Trim());
                CursorInfoText.Text = $"Lat: {latitude:0.#####} Lon: {longitude:0.#####} Value: {value}";
            }
            else
            {
                CursorInfoText.Text = "Lat: - Lon: - Value: -";
            }
        }

        private void MapViewport_MouseLeave(object s, MouseEventArgs e)
        {
            if (!_isPanning && !IsSeabedGradeAreaDragActive)
                CursorInfoText.Text = "Lat: - Lon: - Value: -";
        }

        private void MapViewport_SizeChanged(object s,SizeChangedEventArgs e){if(_currentGrid==null)return;DrawCurrentVectors(_currentGrid);if(_currentSeabedGradeResult!=null)DrawSeabedGradeOverlay(_currentSeabedGradeResult);DrawSeabedGradeSelection();ClampPan();ApplyMapTransform();UpdateScaleBar();}
        private void ZoomAt(Point p,double f){if(_currentGrid==null)return;var old=_zoom;var nz=Math.Max(MinZoom,Math.Min(MaxZoom,old*f));if(Math.Abs(nz-old)<1e-12)return;var ix=(p.X-_panX)/old;var iy=(p.Y-_panY)/old;_zoom=nz;_panX=p.X-ix*nz;_panY=p.Y-iy*nz;ClampPan();ApplyMapTransform();UpdateScaleBar();} private void ResetMapTransform(){_zoom=1;_panX=_panY=0;ApplyMapTransform();UpdateScaleBar();}
        private void ClampPan(){var w=MapViewport.ActualWidth;var h=MapViewport.ActualHeight;if(w<=0||h<=0)return;if(_zoom<=1){_panX=_panY=0;return;}_panX=Math.Max(w-w*_zoom,Math.Min(0,_panX));_panY=Math.Max(h-h*_zoom,Math.Min(0,_panY));} private void ApplyMapTransform(){var matrix=new Matrix(_zoom,0,0,_zoom,_panX,_panY);MapTransform.Matrix=matrix;CurrentVectorTransform.Matrix=matrix;GradeGridTransform.Matrix=matrix;GradeSelectionTransform.Matrix=matrix;ZoomText.Text=$"{_zoom*100:0}%";}
        private bool TryGetRasterCellFromViewport(Point p,out int row,out int col){row=col=0;if(_currentGrid==null||MapViewport.ActualWidth<=0||MapViewport.ActualHeight<=0)return false;var x=(p.X-_panX)/_zoom;var y=(p.Y-_panY)/_zoom;if(x<0||y<0||x>=MapViewport.ActualWidth||y>=MapViewport.ActualHeight)return false;col=Math.Max(0,Math.Min(_currentGrid.Width-1,(int)(x/MapViewport.ActualWidth*_currentGrid.Width)));row=Math.Max(0,Math.Min(_currentGrid.Height-1,(int)(y/MapViewport.ActualHeight*_currentGrid.Height)));return true;}
        private void UpdateScaleBar(){if(_currentGrid==null||MapViewport.ActualWidth<=0||_currentGrid.Latitudes.Length==0||_currentGrid.Longitudes.Length==0){ScaleBarPanel.Visibility=Visibility.Collapsed;return;}var cy=(MapViewport.ActualHeight/2-_panY)/_zoom;cy=Math.Max(0,Math.Min(MapViewport.ActualHeight-1,cy));var t=cy/Math.Max(1,MapViewport.ActualHeight-1);var lat=Interpolate(_currentGrid.Latitudes[0],_currentGrid.Latitudes[_currentGrid.Latitudes.Length-1],t);var min=_currentGrid.Longitudes.Min();var max=_currentGrid.Longitudes.Max();var across=HaversineKilometers(lat,min,lat,max)/_zoom;if(across<=0)return;var target=Math.Max(70,Math.Min(150,MapViewport.ActualWidth*.18));var nice=NiceDistance(across*target/MapViewport.ActualWidth);ScaleBarLine.Width=Math.Max(35,Math.Min(MapViewport.ActualWidth*.35,MapViewport.ActualWidth*nice/across));ScaleBarText.Text=nice>=1?$"{nice:0.##} km":$"{nice*1000:0} m";ScaleBarPanel.Visibility=Visibility.Visible;}
        private DateTime GetSelectedQueryDate(){var selected=(QueryDatePicker.SelectedDate??DateTime.Today).Date;return DateTime.SpecifyKind(selected.AddHours(12),DateTimeKind.Local);}
        private static double NiceDistance(double x){if(x<=0)return 0;var p=Math.Pow(10,Math.Floor(Math.Log10(x)));var n=x/p;return(n>=5?5:n>=2?2:1)*p;} private static double HaversineKilometers(double a,double b,double c,double d){const double R=6371.0088;double r=Math.PI/180,da=(c-a)*r,dl=(d-b)*r;var q=Math.Sin(da/2)*Math.Sin(da/2)+Math.Cos(a*r)*Math.Cos(c*r)*Math.Sin(dl/2)*Math.Sin(dl/2);return 2*R*Math.Asin(Math.Min(1,Math.Sqrt(q)));} private static double Interpolate(double a,double b,double t)=>a+(b-a)*t;
        private static bool TryReadDouble(TextBox box,out double v)=>double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out v); private static bool TryReadInt(TextBox box,out int v)=>int.TryParse(box.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out v)&&v>0; private static string FormatValue(double? v)=>v.HasValue?v.Value.ToString("0.###",CultureInfo.InvariantCulture):"NoData"; private static string FormatObject(object? v)=>v==null?"NoData":v is IFormattable f?f.ToString("0.###",CultureInfo.InvariantCulture)??"NoData":v.ToString()??"NoData";
        private static string BuildResolutionText(GridResult g,GridResolutionMode requestedMode){if(g.Type==EnvironmentType.Seabed)return $"Vector polygon source | Display raster {g.Width} x {g.Height} | Width/Height affect display only";var geometry=TryGetMetadataString(g,"sourceGeometry");if(string.Equals(geometry,"IrregularPointCloud",StringComparison.OrdinalIgnoreCase)){var count=TryGetMetadataString(g,"sourcePointCount")??"?";var spacing=TryGetMetadataDouble(g,"sourceApproximateSpacingKm");var spacingText=spacing.HasValue?$" | Approx point spacing {spacing.Value:0.#} km":string.Empty;var label=g.Type==EnvironmentType.Current?"Irregular current points":"Irregular source points";return $"{label} {count}{spacingText} | Display raster {g.Width} x {g.Height}";}var lat=TryGetMetadataDouble(g,"sourceLatitudeSpacingArcSeconds");var lon=TryGetMetadataDouble(g,"sourceLongitudeSpacingArcSeconds");var source=lat.HasValue&&lon.HasValue?$"Source grid {FormatAngularSpacing(lon.Value)} x {FormatAngularSpacing(lat.Value)}":"Source grid spacing unavailable";return $"{source} | Rendered {g.Width} x {g.Height} | {EffectiveResolutionMode(g,requestedMode)}";}
        private static string EffectiveResolutionMode(GridResult g,GridResolutionMode requestedMode){if(g.Type==EnvironmentType.Seabed)return "DisplayRaster";if(g.Metadata!=null&&g.Metadata.TryGetValue("resolutionMode",out var value)&&value!=null)return value.ToString()??requestedMode.ToString();return requestedMode.ToString();}
        private static double? TryGetMetadataDouble(GridResult g,string key){if(g.Metadata==null||!g.Metadata.TryGetValue(key,out var value)||value==null)return null;try{return Convert.ToDouble(value,CultureInfo.InvariantCulture);}catch{return null;}}
        private static string? TryGetMetadataString(GridResult g,string key){if(g.Metadata==null||!g.Metadata.TryGetValue(key,out var value)||value==null)return null;return Convert.ToString(value,CultureInfo.InvariantCulture);}
        private static string FormatAngularSpacing(double arcSeconds){if(Math.Abs(arcSeconds-60.0)<0.01)return "1' (60\")";if(arcSeconds>=60)return $"{arcSeconds/60.0:0.###}' ({arcSeconds:0.###}\")";return $"{arcSeconds:0.###}\"";}
        private static BitmapSource CreateBitmap(GridResult g){if(g.Type==EnvironmentType.SeabedGrade)return CreateSeabedGradeBitmap(g);if(g.Type==EnvironmentType.Seabed)return CreateSeabedBitmap(g);var px=new byte[checked(g.Width*g.Height*4)];var min=g.Minimum??0;var max=g.Maximum??1;var range=Math.Abs(max-min)<1e-12?1:max-min;for(var i=0;i<g.Values.Length;i++){var o=i*4;var value=g.Values[i];if(!value.HasValue||double.IsNaN(value.Value)||double.IsInfinity(value.Value)){px[o]=245;px[o+1]=245;px[o+2]=245;px[o+3]=255;continue;}var t=Math.Max(0,Math.Min(1,(value.Value-min)/range));var rgb=TurboLike(t);px[o]=rgb.b;px[o+1]=rgb.g;px[o+2]=rgb.r;px[o+3]=255;}var bmp=BitmapSource.Create(g.Width,g.Height,96,96,PixelFormats.Bgra32,null,px,g.Width*4);bmp.Freeze();return bmp;}
        private static BitmapSource CreateSeabedGradeBitmap(GridResult g)
        {
            var px = new byte[checked(g.Width * g.Height * 4)];
            var palette = new (byte r, byte green, byte blue)[]
            {
                (198,239,206),(116,196,134),(48,140,70),
                (255,244,178),(245,205,74),(194,151,16),
                (255,210,153),(242,145,52),(190,88,20),
                (255,190,190),(226,91,91),(166,38,38)
            };
            for (var i = 0; i < g.Values.Length; i++)
            {
                var o = i * 4;
                var value = g.Values[i];
                if (!value.HasValue)
                {
                    px[o] = px[o + 1] = px[o + 2] = 235;
                    px[o + 3] = 255;
                    continue;
                }

                var index = (int)Math.Round(value.Value) - 1;
                if (index < 0 || index >= palette.Length)
                {
                    px[o] = px[o + 1] = px[o + 2] = 235;
                    px[o + 3] = 255;
                    continue;
                }

                var color = palette[index];
                px[o] = color.blue;
                px[o + 1] = color.green;
                px[o + 2] = color.r;
                px[o + 3] = 255;
            }

            var bmp = BitmapSource.Create(g.Width, g.Height, 96, 96,
                PixelFormats.Bgra32, null, px, g.Width * 4);
            bmp.Freeze();
            return bmp;
        }

        private static BitmapSource CreateSeabedBitmap(GridResult g)
        {
            var korea = string.Equals(TryGetMetadataString(g, "classificationScheme"),
                "KoreaDeposit", StringComparison.Ordinal);
            var px = new byte[checked(g.Width * g.Height * 4)];
            for (var i = 0; i < g.Values.Length; i++)
            {
                var o = i * 4;
                var value = g.Values[i];
                if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
                {
                    px[o] = px[o + 1] = px[o + 2] = 245;
                    px[o + 3] = 255;
                    continue;
                }

                byte r, green, blue;
                var category = (int)Math.Round(value.Value);
                if (korea)
                {
                    if (!KoreaSedimentCatalog.TryGet(category, out var definition))
                    {
                        px[o] = px[o + 1] = px[o + 2] = 245;
                        px[o + 3] = 255;
                        continue;
                    }
                    // Color by domestic operational class, never by SHOM index.
                    var mud = definition.MudPercent;
                    if (!mud.HasValue) (r, green, blue) = (104, 104, 104);
                    else if (mud.Value == 0) (r, green, blue) = (255, 255, 0);
                    else if (mud.Value == 50) (r, green, blue) = (245, 250, 92);
                    else if (mud.Value == 70) (r, green, blue) = (153, 232, 240);
                    else if (mud.Value == 80) (r, green, blue) = (200, 255, 255);
                    else (r, green, blue) = (200, 200, 255);
                }
                else
                {
                    if (!ShomSedimentCatalog.TryGet(category, out var definition))
                    {
                        px[o] = px[o + 1] = px[o + 2] = 245;
                        px[o + 3] = 255;
                        continue;
                    }
                    (r, green, blue) = (definition.Red, definition.Green, definition.Blue);
                }
                px[o] = blue;
                px[o + 1] = green;
                px[o + 2] = r;
                px[o + 3] = 255;
            }
            var bmp = BitmapSource.Create(g.Width, g.Height, 96, 96,
                PixelFormats.Bgra32, null, px, g.Width * 4);
            bmp.Freeze();
            return bmp;
        }
        private static (byte r,byte g,byte b) TurboLike(double t){var stops=new (double t,byte r,byte g,byte b)[]{(0.00,48,18,59),(0.20,50,84,179),(0.40,31,174,174),(0.60,150,214,75),(0.80,249,154,28),(1.00,180,4,38)};for(var i=1;i<stops.Length;i++){if(t>stops[i].t)continue;var a=stops[i-1];var b=stops[i];var u=(t-a.t)/(b.t-a.t);return((byte)Math.Round(a.r+(b.r-a.r)*u),(byte)Math.Round(a.g+(b.g-a.g)*u),(byte)Math.Round(a.b+(b.b-a.b)*u));}var z=stops[stops.Length-1];return(z.r,z.g,z.b);}
    }
}
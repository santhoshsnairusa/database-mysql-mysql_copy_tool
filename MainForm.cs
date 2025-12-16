using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using MysqlCopyTool.Services;
using MySqlConnector;

namespace MysqlCopyTool
{
    public class MainForm : Form
    {
        private TextBox txtSourceConn;
        private TextBox txtDestConn;
        private Button btnLoadObjects;
        private Button btnCopySelected;
        private Button btnVerifySelected;
        private Button btnSelectAll;
        private Button btnClearAll;
        private Button btnGenerateScript; // New Button
        private CheckedListBox clbObjects;
        private ProgressBar progressBar1;
        private ListBox txtLog;
        
        // Options
        private CheckBox chkRecreate;
        private CheckBox chkCopyData;
        private CheckBox chkCreateDestSchema;
        private CheckBox chkNoConstraints;
        private CheckBox chkInteractive; // New Checkbox

        private SimpleLogger _logger;
        private MySqlMetadataService _metaService;
        private MySqlCopyService _copyService;
        private MySqlVerifyService _verifyService;

        private CancellationTokenSource _cts;
        private HashSet<string> _completedItems = new HashSet<string>();

        public MainForm()
        {
            InitializeComponent();
            _logger = new SimpleLogger(txtLog);
            _metaService = new MySqlMetadataService();
            _copyService = new MySqlCopyService(_logger);
            _verifyService = new MySqlVerifyService(_logger);
        }

        private void InitializeComponent()
        {
            this.Text = "MySQL Desktop Table/View Copy Tool";
            this.Size = new Size(1100, 700);

            // Layout Panels
            var topPanel = new Panel { Dock = DockStyle.Top, Height = 180, Padding = new Padding(10) };
            var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 150, Padding = new Padding(10) };
            var fillPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };

            this.Controls.Add(fillPanel);
            this.Controls.Add(bottomPanel);
            this.Controls.Add(topPanel);

            // Source Conn
            var lblSrc = new Label { Text = "Source Connection String:", Top = 10, Left = 10, Width = 150 };
            txtSourceConn = new TextBox { Top = 10, Left = 160, Width = 600, Text = "Server='cdc-license-prod.c9o3xkueicir.us-west-2.rds.amazonaws.com';Database='shippro_dev_test_16_06';User=cdcadmin;Password=cdcadmin;CharSet=utf8mb4;" };
            topPanel.Controls.Add(lblSrc);
            topPanel.Controls.Add(txtSourceConn);

            // Dest Conn
            var lblDest = new Label { Text = "Destination Connection String:", Top = 40, Left = 10, Width = 150 };
            txtDestConn = new TextBox { Top = 40, Left = 160, Width = 600, Text = "server=localhost;user=root;password=password;database=dest_db;" };
            topPanel.Controls.Add(lblDest);
            topPanel.Controls.Add(txtDestConn);

            // Checkboxes
            chkRecreate = new CheckBox { Text = "Recreate objects (drop && create)", Top = 70, Left = 160, Width = 200, Checked = true };
            chkCopyData = new CheckBox { Text = "Copy data", Top = 70, Left = 370, Width = 100, Checked = true };
            chkCreateDestSchema = new CheckBox { Text = "Create destination schema if not exists", Top = 70, Left = 480, Width = 250, Checked = false };
            var chkNoConstraints = new CheckBox { Text = "Without Constraints (FKs)", Top = 70, Left = 730, Width = 150, Checked = false };
            chkInteractive = new CheckBox { Text = "Interactive (Prompt each)", Top = 140, Left = 330, Width = 180, Checked = true };
            
            topPanel.Controls.Add(chkRecreate);
            topPanel.Controls.Add(chkCopyData);
            topPanel.Controls.Add(chkCreateDestSchema);
            topPanel.Controls.Add(chkNoConstraints);
            topPanel.Controls.Add(chkInteractive);
            
            this.chkNoConstraints = chkNoConstraints; // Save reference

            // Buttons
            btnLoadObjects = new Button { Text = "Load Objects", Top = 100, Left = 160, Width = 100 };
            btnLoadObjects.Click += BtnLoadObjects_Click;
            topPanel.Controls.Add(btnLoadObjects);

            btnCopySelected = new Button { Text = "Copy Selected", Top = 100, Left = 270, Width = 100, BackColor = Color.LightGreen };
            btnCopySelected.Click += BtnCopySelected_Click;
            topPanel.Controls.Add(btnCopySelected);

            btnVerifySelected = new Button { Text = "Verify Selected", Top = 100, Left = 380, Width = 100 };
            btnVerifySelected.Click += BtnVerifySelected_Click;
            topPanel.Controls.Add(btnVerifySelected);

            btnGenerateScript = new Button { Text = "Gen Script", Top = 100, Left = 490, Width = 100 };
            btnGenerateScript.Click += BtnGenerateScript_Click;
            topPanel.Controls.Add(btnGenerateScript);

            btnSelectAll = new Button { Text = "Select All", Top = 140, Left = 160, Width = 75 };
            btnSelectAll.Click += (s, e) => SetAllChecked(true);
            topPanel.Controls.Add(btnSelectAll);

            btnClearAll = new Button { Text = "Clear All", Top = 140, Left = 240, Width = 75 };
            btnClearAll.Click += (s, e) => SetAllChecked(false);
            topPanel.Controls.Add(btnClearAll);

            // CheckListBox
            clbObjects = new CheckedListBox { Dock = DockStyle.Fill };
            // Enable Owner Draw for custom colors
            clbObjects.DrawMode = DrawMode.OwnerDrawFixed; 
            clbObjects.DrawItem += ClbObjects_DrawItem;
            fillPanel.Controls.Add(clbObjects);

            // Bottom Logger
            progressBar1 = new ProgressBar { Dock = DockStyle.Top, Height = 20 };
            bottomPanel.Controls.Add(progressBar1);
            
            txtLog = new ListBox { Dock = DockStyle.Fill }; // Using ListBox as requested or simple log area
            // Making it look like log
            bottomPanel.Controls.Add(txtLog);
            txtLog.BringToFront();
        }

        private void SetAllChecked(bool state)
        {
            for (int i = 0; i < clbObjects.Items.Count; i++)
            {
                clbObjects.SetItemChecked(i, state);
            }
        }

        private async void BtnLoadObjects_Click(object sender, EventArgs e)
        {
            try
            {
                btnLoadObjects.Enabled = false;
                _logger.Log("Connecting to source...");
                var objects = await _metaService.GetObjectsAsync(txtSourceConn.Text);
                
                clbObjects.Items.Clear();
                _completedItems.Clear(); // Clear previous state
                foreach (var obj in objects)
                {
                    clbObjects.Items.Add(obj);
                }
                _logger.Log($"Loaded {objects.Count} objects.");
            }
            catch (Exception ex)
            {
                _logger.LogError("Failed to load objects", ex);
            }
            finally
            {
                btnLoadObjects.Enabled = true;
            }
        }

        private async void BtnCopySelected_Click(object sender, EventArgs e)
        {
            var selected = clbObjects.CheckedItems.Cast<DbObject>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Please select objects to copy.");
                return;
            }

            try
            {
                SetUIBusy(true);
                _cts = new CancellationTokenSource();
                _logger.Log("Starting Copy Process...");

                if (chkCreateDestSchema.Checked)
                {
                   await CreateDestinationDatabaseIfNeeded(txtDestConn.Text);
                }

                Func<string, Task<bool>> confirmCallback = null;
                if (chkInteractive.Checked)
                {
                    confirmCallback = (msg) => 
                    {
                        var result = MessageBox.Show(msg, "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        return Task.FromResult(result == DialogResult.Yes);
                    };
                }

                await _copyService.CopyObjectsAsync(
                    txtSourceConn.Text,
                    txtDestConn.Text,
                    selected,
                    chkRecreate.Checked,
                    chkCopyData.Checked,
                    chkNoConstraints.Checked,
                    confirmCallback,
                    (processedName) => 
                    {
                        // On Object Processed
                        this.Invoke((MethodInvoker)delegate {
                            _completedItems.Add(processedName);
                            // Invalidate to trigger repaint with green color
                            // We might want to optimize by invalidating only the item region, but full refresh is fine here.
                            clbObjects.Invalidate();
                        });
                    },
                    _cts.Token
                );

                _logger.Log("Copy Process Completed.");
                MessageBox.Show("Process Completed Successfully!", "Status", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                _logger.LogError("Copy Process Failed", ex);
            }
            finally
            {
                SetUIBusy(false);
            }
        }

        private async Task CreateDestinationDatabaseIfNeeded(string connString)
        {
             try
             {
                 var builder = new MySqlConnectionStringBuilder(connString);
                 string targetDb = builder.Database;
                 
                 // Connect without DB to check/create
                 builder.Database = ""; 
                 
                 await using var conn = new MySqlConnection(builder.ConnectionString);
                 await conn.OpenAsync();
                 
                 var cmd = new MySqlCommand($"CREATE DATABASE IF NOT EXISTS `{targetDb}`", conn);
                 await cmd.ExecuteNonQueryAsync();
                 
                 _logger.Log($"Ensured database '{targetDb}' exists.");
             }
             catch(Exception ex)
             {
                 _logger.LogError("Failed to create destination database", ex);
                 throw;
             }
        }

        private async void BtnVerifySelected_Click(object sender, EventArgs e)
        {
            var selected = clbObjects.CheckedItems.Cast<DbObject>().ToList();
            if (selected.Count == 0) return;

            try
            {
                SetUIBusy(true);
                _cts = new CancellationTokenSource();
                _logger.Log("Starting Verification...");

                await _verifyService.VerifyObjectsAsync(
                    txtSourceConn.Text, 
                    txtDestConn.Text, 
                    selected, 
                    _cts.Token);
                
                _logger.Log("Verification Completed.");
            }
            catch (Exception ex)
            {
                _logger.LogError("Verification FAILED", ex);
            }
            finally
            {
                SetUIBusy(false);
            }
        }

        private async void BtnGenerateScript_Click(object sender, EventArgs e)
        {
            var selected = clbObjects.CheckedItems.Cast<DbObject>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("Please select objects to generate script for.");
                return;
            }

            using (var sfd = new SaveFileDialog())
            {
                sfd.Filter = "SQL Script (*.sql)|*.sql|All Files (*.*)|*.*";
                sfd.FileName = $"backup_{DateTime.Now:yyyyMMdd_HHmmss}.sql";
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        SetUIBusy(true);
                        _cts = new CancellationTokenSource();
                        _logger.Log($"Generating script to {sfd.FileName}...");

                        await _copyService.GenerateScriptAsync(
                            txtSourceConn.Text,
                            sfd.FileName,
                            selected,
                            chkCopyData.Checked,
                            _cts.Token
                        );

                        _logger.Log("Script Generation Completed.");
                        MessageBox.Show("Script generated successfully!");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError("Script Generation Failed", ex);
                        MessageBox.Show($"Error: {ex.Message}");
                    }
                    finally
                    {
                        SetUIBusy(false);
                    }
                }
            }
        }

        private void SetUIBusy(bool busy)
        {
            btnLoadObjects.Enabled = !busy;
            btnCopySelected.Enabled = !busy;
            btnVerifySelected.Enabled = !busy;
            btnGenerateScript.Enabled = !busy;
            progressBar1.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
        }

        private void ClbObjects_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;

            var obj = clbObjects.Items[e.Index] as DbObject;
            if (obj == null) return;

            // Draw Background
            e.DrawBackground();

            // Determine Color
            Brush brush = Brushes.Black;
            if (_completedItems.Contains(obj.Name))
            {
                brush = Brushes.Green;
            }

            // Draw CheckBox (Since it is OwnerDrawFixed, CheckedListBox doesn't draw checkboxes automatically if we fully override?
            // Actually for CheckedListBox, DrawMode.OwnerDrawFixed only affects the text area if we don't handle everything?
            // CheckedListBox is tricky with OwnerDraw. 
            // Standard ListBox OwnerDraw doesn't have checkboxes. CheckedListBox does.
            // But if we set DrawMode to OwnerDrawFixed, we are responsible for drawing.
            // However, the checkboxes are drawn by the system if we don't mess it up too much, OR we have to draw them.
            // Correction: For CheckedListBox, OwnerDraw IS supported but we must handle it.
            // Let's rely on standard text drawing but just change brush.
            // Warning: In CheckedListBox, the check box might not appear if we just fill background and text.
            // We need to preserve the check box. 
            // A common workaround is to let the system draw the checkbox, but CheckedListBox doesn't expose that easily in DrawItem.
            // Actually, we can use TextRenderer or Graphics.DrawString. The CheckBox is drawn if we don't fully clobber it?
            // No, OwnerDraw means we draw the entry.
            // Let's try simple text drawing. If check boxes disappear, we might need a workaround.
            // Workaround: We can't easily draw the native checkbox. 
            // A better approach for "Green Text" in a WinForms CheckedListBox without reimplementing checkboxes is hard.
            // ALTERNATIVE: Don't use OwnerDraw. Use a separate list or update the item TEXT to include "(Done)".
            // BUT user asked for "font color".
            // So we MUST use OwnerDraw. 
            // We can draw the checkbox using ControlPaint.DrawCheckBox.
            
            // Draw Checkbox
            var constCheckSize = 13;
            var checkState = clbObjects.GetItemChecked(e.Index) ? ButtonState.Checked : ButtonState.Normal;
            // Rectangle for checkbox
            var rectCheck = new Rectangle(e.Bounds.X + 1, e.Bounds.Y + 2, constCheckSize, constCheckSize);
            ControlPaint.DrawCheckBox(e.Graphics, rectCheck, checkState);

            // Draw Text
            var text = obj.ToString();
            var font = e.Font;
            // Adjust bounds to not overlap checkbox
            var textBounds = new Rectangle(e.Bounds.X + constCheckSize + 4, e.Bounds.Y, e.Bounds.Width - constCheckSize - 4, e.Bounds.Height);
            
            e.Graphics.DrawString(text, font, brush, textBounds, StringFormat.GenericDefault);
            
            // Draw Focus Rectangle
            e.DrawFocusRectangle();
        }
    }
}

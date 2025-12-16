using System;
using System.Windows.Forms;

namespace MysqlCopyTool.Services
{
    public class SimpleLogger
    {
        private readonly ListBox _listBox;
        private readonly Control _syncContext;

        public SimpleLogger(ListBox listBox)
        {
            _listBox = listBox;
            _syncContext = listBox;
        }

        public void Log(string message)
        {
            if (_listBox.InvokeRequired)
            {
                _listBox.Invoke(new Action(() => Log(message)));
            }
            else
            {
                string timestamp = DateTime.Now.ToString("HH:mm:ss");
                _listBox.Items.Add($"[{timestamp}] {message}");
                _listBox.TopIndex = _listBox.Items.Count - 1;
            }
        }

        public void LogError(string message, Exception ex)
        {
            Log($"ERROR: {message} - {ex.Message}");
        }
    }
}

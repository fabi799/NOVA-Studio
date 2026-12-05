using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Windows.Threading;

namespace Nova;

/// <summary>
/// Manages the Windows notification-area icon and context menu independently of window layout.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly NotifyIcon tray = new();
    private ContextMenuStrip? trayMenu;
    private bool disposed;

    public TrayController(
        Dispatcher dispatcher,
        Action restoreAction,
        Action<string> loadDesignAction,
        Action<string> selectProfileAction,
        Action toggleGamingAction,
        Action togglePausedAction,
        Action toggleScreenOffAction,
        Action reconnectAction,
        Action openSettingsAction,
        Action exitAction,
        Action<Action> safeInvoke)
    {
        string iconPath = Path.Combine(AppContext.BaseDirectory, "nova.ico");
        if (File.Exists(iconPath))
        {
            tray.Icon = new Icon(iconPath);
        }
        tray.Text = "NOVA Studio";
        tray.DoubleClick += (_, _) => dispatcher.BeginInvoke(restoreAction);

        BuildMenu(
            dispatcher,
            restoreAction,
            loadDesignAction,
            selectProfileAction,
            toggleGamingAction,
            togglePausedAction,
            toggleScreenOffAction,
            reconnectAction,
            openSettingsAction,
            exitAction,
            safeInvoke);

        tray.Visible = true;
    }

    public void SetVisible(bool visible)
    {
        if (!disposed)
        {
            tray.Visible = visible;
        }
    }

    public void SetStatusText(string text)
    {
        if (!disposed)
        {
            tray.Text = text.Length <= 63 ? text : text[..63];
        }
    }

    private void BuildMenu(
        Dispatcher dispatcher,
        Action restoreAction,
        Action<string> loadDesignAction,
        Action<string> selectProfileAction,
        Action toggleGamingAction,
        Action togglePausedAction,
        Action toggleScreenOffAction,
        Action reconnectAction,
        Action openSettingsAction,
        Action exitAction,
        Action<Action> safeInvoke)
    {
        trayMenu?.Dispose();
        trayMenu = new ContextMenuStrip();

        AddItem("Abrir NOVA Studio", restoreAction);

        var designs = new ToolStripMenuItem("Diseño");
        designs.DropDownOpening += (_, _) =>
        {
            designs.DropDownItems.Clear();
            if (!Directory.Exists(Store.Projects))
            {
                return;
            }
            foreach (string file in Directory.GetFiles(Store.Projects, "*.json"))
            {
                try
                {
                    string target = file;
                    string name = Store.Load(target).Name;
                    designs.DropDownItems.Add(name, null, (_, _) =>
                        dispatcher.BeginInvoke(() => safeInvoke(() => loadDesignAction(target))));
                }
                catch (Exception ex)
                {
                    Store.Log(ex);
                }
            }
        };
        trayMenu.Items.Add(designs);

        var profiles = new ToolStripMenuItem("Perfil");
        foreach (string profile in new[] { "Eficiencia", "Equilibrado", "Fluidez", "Personalizado" })
        {
            string p = profile;
            profiles.DropDownItems.Add(p, null, (_, _) =>
                dispatcher.BeginInvoke(() => safeInvoke(() => selectProfileAction(p))));
        }
        trayMenu.Items.Add(profiles);

        AddItem("Activar / desactivar gaming", toggleGamingAction);
        AddItem("Pausar / continuar pantalla", togglePausedAction);
        AddItem("Apagar / encender pantalla", toggleScreenOffAction);
        AddItem("Reconectar", reconnectAction);
        AddItem("Configuración", openSettingsAction);
        trayMenu.Items.Add(new ToolStripSeparator());
        AddItem("Salir", exitAction);

        tray.ContextMenuStrip = trayMenu;

        void AddItem(string label, Action action)
        {
            trayMenu.Items.Add(label, null, (_, _) =>
                dispatcher.BeginInvoke(() => safeInvoke(action)));
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        tray.Visible = false;
        tray.Dispose();
        trayMenu?.Dispose();
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using ARSTConfig;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json;
using System.Xml.Linq;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using System.Security.Principal;
using System.Threading;
using System.Runtime.CompilerServices;
using System.Diagnostics;

namespace routApiTest
{
    public partial class Form1 : Form
    {
        ProtocolClient protocol;
        aConfg confg = new aConfg();

        List<string> cmdList = new List<string>();

        int aliveInterval = 0;
        string targetDeviceName = "", lastUrl = "";
        bool isSSHCommandSendet = false, isConnected = false;

        public Form1()
        {
            InitializeComponent();
            appendLog("Initializing application...");
            
            try
            {
                appendLog("Reading config...");
                confg.init(Path.Combine(Application.StartupPath, "cfg.ini"));
                
                textBox1.Text = confg.read("fullMainURL");
                textBox2.Text = confg.read("doubleUrl");

                if (textBox1.Text != "") checkBox2.Checked = true;
                if (textBox2.Text != "") checkBox3.Checked = true;
                if (textBox1.Text != "" || textBox2.Text != "") button1.Enabled = true;

                textBoxReceiverName.Text = confg.read("receiverName");
                textBoxSenderName.Text = confg.read("senderName");
                txtMainAccessKey.Text = confg.read("key");
                checkBox4.Checked = Convert.ToBoolean(confg.read("autoStart"));

                targetDeviceName = textBoxSenderName.Text;
                txtTargetAccessKey.Text = txtMainAccessKey.Text;

                appendLog("Initialize complete!\n\n\n");

                if (checkBox4.Checked) initClient();
            }
            catch(Exception ex)
            {
                error(ex.Message, "APPLICATION_INIT_ERROR");
            }
        }

        void appendLog(string text)
        {
            richTextBox1.AppendText(text + "\n");
        }

        void error(string text, string code)
        {
            MessageBox.Show(text, code, MessageBoxButtons.OK, MessageBoxIcon.Error);
            appendLog($"Error::{code}: {text}");
        }

        private async void button1_Click(object sender, EventArgs e)
        {
            initClient();
        }

        void initClient()
        {
            appendLog("\nInitializing client...");

            string doubleUrl = "", mainUrl = "";

            if (checkBox2.Checked || checkBox3.Checked)
            {
                if (checkBox2.Checked) mainUrl = textBox1.Text;
                if (checkBox3.Checked) doubleUrl = textBox2.Text;

                appendLog($"mainUrl='{mainUrl}' doubleUrl='{doubleUrl}'");

                if (mainUrl != "" && lastUrl != mainUrl) startClient(mainUrl);
                else if (doubleUrl != "" && lastUrl != doubleUrl) startClient(doubleUrl);
                else
                {
                    restartTimer.Stop();
                    protocol.Stop();
                    button3.Enabled = false;
                    button1.Enabled = true;
                    appendLog("\n\nПерезапуск отменён...");
                    return;
                }
            }
        }

        async void startClient(string serverUrl)
        {
            appendLog("\nStarting client: " + serverUrl);

            try
            {
                if (string.IsNullOrWhiteSpace(serverUrl)) throw new Exception("Серверный URL не должен содержать одни пробелы.");
                protocol = new ProtocolClient(serverUrl, targetDeviceName, txtMainAccessKey.Text);

                protocol.OnLog += Protocol_OnLog;
                protocol.OnMessage += (msg) =>
                {
                    if (msg.Length < 200) appendLog($"\n--- Данные с сервера: {msg} ---");
                    else appendLog($"\n--- Число символов строки данных с сервера: {msg.Length} ---");

                    if (msg.StartsWith("STATUS"))
                    {
                        msg = msg.Remove(0, 7);
                        //appendLog("Статусное сообщение принято: " + msg);
                        string status = msg.Split(':')[0];
                        string messageText = msg.Remove(0, status.Length + 1);

                        try
                        {
                            if (status.Contains("YOU_CONNECTED"))
                            {
                                int ttl = Convert.ToInt32(messageText.Trim());
                                aliveInterval = (ttl - 10) * 1000;

                                keepAliveTimer.Interval = aliveInterval;
                                keepAliveTimer.Start();

                                appendLog($"Интервал TTL изменён на {aliveInterval / 1000} сек.");
                            }
                            else if (status.StartsWith("INVALID") || status.EndsWith("DENIED"))
                            {
                                MessageBox.Show($"Статус: {status}\nТекст предупреждения: {messageText}", "Предупреждение сервера!", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
                                appendLog("Server error status: " + msg);
                            }
                            else if (status.StartsWith("OPERATION_SUCCESS"))
                            {
                                appendLog("Серверная операция обработана успешно.");
                                if (isSSHCommandSendet)
                                {
                                    appendToChat("Данные SSH: " + messageText);
                                    isSSHCommandSendet = false;
                                }
                            }
                            else if (status.StartsWith("OPERATION_EXEC")) appendLog("Операция обрабатывается: " + messageText);
                        }
                        catch (Exception ex)
                        {
                            error(ex.Message, "STATUS_PARSE_ERROR");
                        }
                    }
                    else
                    {
                        appendLog("Parsing message...");

                        try
                        {
                            string usrName = msg.Split(':')[0];
                            string messageText = msg.Remove(0, usrName.Length + 1);

                            if (checkBox1.Checked)
                            {
                                if (messageText.StartsWith("CMD"))
                                {
                                    messageText = messageText.Remove(0, 3);
                                    appendToChat($"(cmdMode online) Command attached from {usrName}: \"{messageText}\"");

                                    string[] data = new string[2];
                                    if (messageText.Contains("=")) data = messageText.Split('=');
                                    else data[0] = messageText;

                                    start(data[0], data[1]);
                                }
                                else appendToChat($"(cmdMode online) {usrName}: \"{messageText}\"");
                            }
                            else appendToChat($"{usrName}: \"{messageText}\"");
                        }
                        catch (Exception ex)
                        {
                            error(ex.Message, "MESSAGE_PARSE_ERROR");
                        }
                    }
                };

                protocol.OnConnected += () =>
                {
                    appendLog("Connected to server!");
                    isConnected = true;
                    button3.Enabled = true;
                    button1.Enabled = false;
                    sendKeepAlive();
                };

                protocol.OnDisconnected += () =>
                {
                    if (isConnected)
                    {
                        isConnected = false;
                        protocol.Stop();
                        button3.Enabled = false;
                        button1.Enabled = true;
                        appendLog("Disconnected.");
                        keepAliveTimer.Stop();

                        if (checkBox2.Checked || checkBox3.Checked)
                        {
                            if (textBox1.Text != "" || textBox2.Text != "")
                            {
                                button3.Enabled = true;
                                button1.Enabled = false;

                                if (lastUrl == "")
                                {
                                    appendLog("Awaiting to restart client with double url...");
                                    lastUrl = serverUrl;
                                    this.BeginInvoke(new Action(() => { restartTimer.Start(); }));
                                }
                                else
                                {
                                    lastUrl = "";
                                    button3.Enabled = false;
                                    button1.Enabled = true;
                                    appendLog("Client start not seccessful.");
                                }
                            }
                            else
                            {
                                button3.Enabled = false;
                                button1.Enabled = true;
                            }
                        }
                        else
                        {
                            button3.Enabled = false;
                            button1.Enabled = true;
                        }
                    }
                };

                await protocol.StartAsync();
            }
            catch (Exception ex)
            {
                protocol.Stop();
                button3.Enabled = false;
                button1.Enabled = true;
                restartTimer.Stop();
                error("Target url: " + serverUrl + ": " + ex.Message, "CONNECTING_ERROR");
            }
        }

        void start(string path, string args)
        {
            try
            {
                Process p = new Process();
                p.StartInfo.FileName = path;
                p.StartInfo.WorkingDirectory = Path.GetDirectoryName(path);
                p.StartInfo.Arguments = args;
                p.Start();
            }
            catch(Exception ex)
            {
                error(ex.Message, "START_PROCESS_ERROR");
            }
        }

        private void Protocol_OnLog(string obj)
        {
            appendLog("[ PROTOCOL CLIENT ] " + obj);
        }

        private void textBox1_TextChanged(object sender, EventArgs e)
        {
            if (textBox1.Text != "") button1.Enabled = true;
            else button1.Enabled = false;
        }

        void appendToChat(string text)
        {
            richTextBox3.AppendText(text + "\n");
        }

        private void button2_Click(object sender, EventArgs e)
        {
            string json = JsonConvert.SerializeObject(new
            {
                type = "SESSION_START",
                name = targetDeviceName,
                to = textBoxReceiverName.Text,
                accessKey = txtTargetAccessKey.Text,
                payload = richTextBox2.Text
            });

            richTextBox2.Clear();
            protocol.Send(json);
            appendLog($"Sent SESSION_START('{json}')");
        }

        private void keepAliveTimer_Tick(object sender, EventArgs e)
        {
            sendKeepAlive();
        }

        void sendKeepAlive()
        {
            if (protocol != null) protocol.SendKeepAlive(targetDeviceName);
        }

        private void textBoxReceiverName_TextChanged(object sender, EventArgs e)
        {
            
        }

        private void button3_Click(object sender, EventArgs e)
        {
            if (protocol != null)
            {
                string json = $"{{\"type\":\"CONN_STOP\"}}";
                protocol.Send(json);
                protocol.Stop();
                keepAliveTimer.Stop();
                button3.Enabled = false;
                button1.Enabled = true;
                appendLog($"Sent CONN_STOP and closed connection('{json}')");
            }
        }

        private void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            appendLog("Saving...");

            try
            {
                confg.write("fullMainURL", textBox1.Text);
                confg.write("doubleUrl", textBox2.Text);
                confg.write("senderName", textBoxSenderName.Text);
                confg.write("receiverName", textBoxReceiverName.Text);
                confg.write("key", txtMainAccessKey.Text);
            }
            catch (Exception ex)
            {
                error(ex.Message, "SAVING_ERROR");
            }
        }

        private void textBoxSenderName_TextChanged(object sender, EventArgs e)
        {
            targetDeviceName = textBoxSenderName.Text;
        }

        private void button4_Click(object sender, EventArgs e)
        {
            string json = JsonConvert.SerializeObject(new
            {
                type = "SESSION_START",
                name = targetDeviceName,
                to = "",
                mode = "SSH_S",
                accessKey = txtTargetAccessKey.Text,
                payload = richTextBox2.Text
            });

            richTextBox2.Clear();
            protocol.Send(json);
            appendLog($"Sent SESSION_START with SSH mode('{json}')");
            isSSHCommandSendet = true;
        }

        private void txtMainAccessKey_TextChanged(object sender, EventArgs e)
        {
            txtTargetAccessKey.Text = txtMainAccessKey.Text;
        }

        private void checkBox4_CheckedChanged(object sender, EventArgs e)
        {
            confg.write("autoStart", checkBox4.Checked.ToString());
        }

        private void restartTimer_Tick(object sender, EventArgs e)
        {
            restartTimer.Stop();
            initClient();
        }

        private void checkBox1_CheckedChanged(object sender, EventArgs e)
        {
            button5.Enabled = checkBox1.Checked;
        }
    }
}

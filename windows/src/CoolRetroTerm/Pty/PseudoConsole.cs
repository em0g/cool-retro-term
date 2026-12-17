// The Windows pseudo console (ConPTY): it plays the part that the Unix pty (kpty) plays
// in upstream's qmltermwidget. A program runs attached to it; what the program writes
// comes out of a pipe as UTF-8 text with VT sequences, and what is written into the
// other pipe arrives at the program as keyboard input.
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using CoolRetroTerm.Native;
using Microsoft.Win32.SafeHandles;

namespace CoolRetroTerm.Pty
{
    internal sealed unsafe class PseudoConsole : IDisposable
    {
        IntPtr hpc;
        IntPtr process, thread;
        readonly SafeFileHandle inputWrite, outputRead;
        readonly FileStream input;
        readonly FileStream output;
        readonly object writeLock = new object();
        readonly object processLock = new object();
        readonly ManualResetEventSlim ended = new ManualResetEventSlim(false);
        uint exitCode;
        int disposed;

        public int ProcessId { get; }

        /// <summary>Text the program wrote. Called on a thread of its own.</summary>
        public event Action<byte[], int> Output;

        /// <summary>The program ended, and all it wrote has been read.</summary>
        public event Action<uint> Exited;

        PseudoConsole(IntPtr hpc, Kernel32.PROCESS_INFORMATION pi, SafeFileHandle inputWrite, SafeFileHandle outputRead)
        {
            this.hpc = hpc;
            process = pi.hProcess;
            thread = pi.hThread;
            ProcessId = pi.dwProcessId;
            this.inputWrite = inputWrite;
            this.outputRead = outputRead;
            input = new FileStream(inputWrite, FileAccess.Write, 1, false);
            output = new FileStream(outputRead, FileAccess.Read, 1, false);
        }

        public static PseudoConsole Start(string commandLine, string workingDirectory, int cols, int rows)
        {
            if (!Kernel32.CreatePipe(out SafeFileHandle inputRead, out SafeFileHandle inputWrite, IntPtr.Zero, 0))
                throw new Win32Exception();
            if (!Kernel32.CreatePipe(out SafeFileHandle outputRead, out SafeFileHandle outputWrite, IntPtr.Zero, 0))
                throw new Win32Exception();

            var size = new Kernel32.COORD { X = (short)Math.Max(1, cols), Y = (short)Math.Max(1, rows) };
            int hr = Kernel32.CreatePseudoConsole(size, inputRead, outputWrite, 0, out IntPtr hpc);
            if (hr != 0) throw new Win32Exception(hr, "CreatePseudoConsole failed");

            // The pseudo console holds its own copies of these ends now.
            inputRead.Dispose();
            outputWrite.Dispose();

            IntPtr attrSize = IntPtr.Zero;
            Kernel32.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
            IntPtr attrList = Marshal.AllocHGlobal(attrSize);
            try
            {
                if (!Kernel32.InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
                    throw new Win32Exception();
                if (!Kernel32.UpdateProcThreadAttribute(attrList, 0, Kernel32.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
                        hpc, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception();

                var si = new Kernel32.STARTUPINFOEX();
                si.StartupInfo.cb = Marshal.SizeOf<Kernel32.STARTUPINFOEX>();
                // No standard handles of ours: the program gets the pseudo console's.
                si.StartupInfo.dwFlags = Kernel32.STARTF_USESTDHANDLES;
                si.lpAttributeList = attrList;

                string dir = workingDirectory;
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = null;

                char[] cmd = (commandLine + "\0").ToCharArray();
                Kernel32.PROCESS_INFORMATION pi;
                fixed (char* pcmd = cmd)
                {
                    if (!Kernel32.CreateProcessW(null, pcmd, IntPtr.Zero, IntPtr.Zero, false,
                            Kernel32.EXTENDED_STARTUPINFO_PRESENT | Kernel32.CREATE_UNICODE_ENVIRONMENT,
                            IntPtr.Zero, dir, ref si, out pi))
                    {
                        var err = new Win32Exception();
                        Kernel32.ClosePseudoConsole(hpc);
                        throw new Win32Exception(err.NativeErrorCode, "Could not start \"" + commandLine + "\": " + err.Message);
                    }
                }
                var pc = new PseudoConsole(hpc, pi, inputWrite, outputRead);
                return pc;
            }
            finally
            {
                Kernel32.DeleteProcThreadAttributeList(attrList);
                Marshal.FreeHGlobal(attrList);
            }
        }

        /// <summary>Starts the threads that read the output and wait for the program to end.</summary>
        public void Run()
        {
            var reader = new Thread(ReadLoop) { IsBackground = true, Name = "pty reader" };
            reader.Start();
            var waiter = new Thread(() =>
            {
                Kernel32.WaitForSingleObject(process, Kernel32.INFINITE);
                lock (processLock)
                {
                    Kernel32.GetExitCodeProcess(process, out exitCode);
                    Kernel32.CloseHandle(process);
                    process = IntPtr.Zero;
                }
                ended.Set();
                // The output pipe stays open until the pseudo console is closed, even after the
                // program has ended; closing it lets the reader see the end of the output.
                ClosePc();
            })
            { IsBackground = true, Name = "pty waiter" };
            waiter.Start();
        }

        void ReadLoop()
        {
            var buffer = new byte[65536];
            try
            {
                while (true)
                {
                    int n = output.Read(buffer, 0, buffer.Length);
                    if (n <= 0) break;
                    Output?.Invoke(buffer, n);
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            ended.Wait(3000);
            Exited?.Invoke(exitCode);
        }

        void ClosePc()
        {
            IntPtr h = Interlocked.Exchange(ref hpc, IntPtr.Zero);
            if (h != IntPtr.Zero) Kernel32.ClosePseudoConsole(h);
        }

        public void Write(byte[] data)
        {
            if (data.Length == 0 || disposed != 0) return;
            lock (writeLock)
            {
                try
                {
                    input.Write(data, 0, data.Length);
                    input.Flush();
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }

        public void Write(string text) => Write(Encoding.UTF8.GetBytes(text));

        public void Resize(int cols, int rows)
        {
            IntPtr h = hpc;
            if (h == IntPtr.Zero) return;
            Kernel32.ResizePseudoConsole(h, new Kernel32.COORD { X = (short)Math.Max(1, cols), Y = (short)Math.Max(1, rows) });
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            try { input.Dispose(); } catch { }
            ClosePc();
            lock (processLock)
            {
                // A program still running when its window closes is ended, as a pty hangup would.
                if (process != IntPtr.Zero) Kernel32.TerminateProcess(process, 1);
            }
            try { output.Dispose(); } catch { }
            if (thread != IntPtr.Zero) { Kernel32.CloseHandle(thread); thread = IntPtr.Zero; }
        }
    }
}

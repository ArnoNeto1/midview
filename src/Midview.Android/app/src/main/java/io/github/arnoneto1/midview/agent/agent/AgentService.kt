package io.github.arnoneto1.midview.agent.agent

import android.app.ActivityManager
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.util.Log
import io.github.arnoneto1.midview.agent.apps.AppBlockStore
import io.github.arnoneto1.midview.agent.apps.AppCloser
import io.github.arnoneto1.midview.agent.apps.AppSuspender
import io.github.arnoneto1.midview.agent.apps.InstalledApps
import io.github.arnoneto1.midview.agent.apps.PackageWatcher
import io.github.arnoneto1.midview.agent.control.AndroidControlTarget
import io.github.arnoneto1.midview.agent.files.TeacherFiles
import io.github.arnoneto1.midview.agent.find.AndroidRingOutput
import io.github.arnoneto1.midview.agent.find.FindRinger
import io.github.arnoneto1.midview.agent.find.Finder
import io.github.arnoneto1.midview.agent.home.androidHomeArranger
import io.github.arnoneto1.midview.agent.identity.AgentIdentity
import io.github.arnoneto1.midview.agent.identity.TRUSTED_MASTERS_FILE
import io.github.arnoneto1.midview.agent.identity.TrustedMasters
import io.github.arnoneto1.midview.agent.lab.LabConfigStore
import io.github.arnoneto1.midview.agent.leave.PhoneLeaving
import io.github.arnoneto1.midview.agent.lock.LockActivity
import io.github.arnoneto1.midview.agent.lock.ScreenLock
import io.github.arnoneto1.midview.agent.net.ChatHandler
import io.github.arnoneto1.midview.agent.net.ClassFolderHandler
import io.github.arnoneto1.midview.agent.net.CommandHandler
import io.github.arnoneto1.midview.agent.net.DiscoveryResponder
import io.github.arnoneto1.midview.agent.net.LockScreenHandler
import io.github.arnoneto1.midview.agent.net.ScreenStreamHandler
import io.github.arnoneto1.midview.agent.net.ThumbnailHandler
import io.github.arnoneto1.midview.agent.net.TlsServer
import io.github.arnoneto1.midview.agent.notifications.NotificationSweeper
import io.github.arnoneto1.midview.agent.optimize.AdblockDns
import io.github.arnoneto1.midview.agent.optimize.AndroidDnsNetwork
import io.github.arnoneto1.midview.agent.optimize.DnsWatcher
import io.github.arnoneto1.midview.agent.optimize.OptimizeStore
import io.github.arnoneto1.midview.agent.optimize.Optimizer
import io.github.arnoneto1.midview.agent.pairing.PairingFlow
import io.github.arnoneto1.midview.agent.policy.AndroidDevicePolicyGateway
import io.github.arnoneto1.midview.agent.policy.LockScreenKeeper
import io.github.arnoneto1.midview.agent.policy.SchoolNetwork
import io.github.arnoneto1.midview.agent.policy.TimedFree
import io.github.arnoneto1.midview.agent.programs.SilentUninstaller
import io.github.arnoneto1.midview.agent.programs.TeacherPrograms
import io.github.arnoneto1.midview.agent.protocol.CommandResult
import io.github.arnoneto1.midview.agent.provisioning.CableSetup
import io.github.arnoneto1.midview.agent.screen.BitmapJpeg
import io.github.arnoneto1.midview.agent.screen.CaptureCadence
import io.github.arnoneto1.midview.agent.screen.FrameCredit
import io.github.arnoneto1.midview.agent.screen.ScreenCaptureService
import io.github.arnoneto1.midview.agent.screen.ScreenWake
import io.github.arnoneto1.midview.agent.screen.ThumbnailPicture
import io.github.arnoneto1.midview.agent.sites.BlockVpnService
import io.github.arnoneto1.midview.agent.sites.ChromeConfig
import io.github.arnoneto1.midview.agent.sites.ChromeDataClear
import io.github.arnoneto1.midview.agent.sites.ChromePolicy
import io.github.arnoneto1.midview.agent.sites.InternetBlock
import io.github.arnoneto1.midview.agent.sites.OtherBrowsers
import io.github.arnoneto1.midview.agent.sites.SiteBlockStore
import io.github.arnoneto1.midview.agent.sites.SitePolicy
import io.github.arnoneto1.midview.agent.status.StatusImage
import io.github.arnoneto1.midview.agent.talk.TeacherTalk
import io.github.arnoneto1.midview.agent.ui.PairingCodeActivity
import io.github.arnoneto1.midview.agent.update.ApkFingerprint
import io.github.arnoneto1.midview.agent.update.ApkUpdateStore
import io.github.arnoneto1.midview.agent.update.ApkUpdater
import io.github.arnoneto1.midview.agent.update.ApkUpload
import io.github.arnoneto1.midview.agent.update.PackageApkReader
import io.github.arnoneto1.midview.agent.update.SelfInstaller
import io.github.arnoneto1.midview.agent.wallpaper.AndroidWallpaper
import io.github.arnoneto1.midview.agent.wallpaper.TeacherWallpaper
import io.github.arnoneto1.midview.agent.wallpaper.TeacherWallpaperScreens
import java.io.File
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

// The Midview agent on the phone: always running (a foreground service with
// its fixed notification, started again after every restart), it answers
// the teacher's search (UDP 28901), takes pairing and commands (TLS 28900)
// and serves the screen (TLS 5901: the grid's thumbnail, the big window and
// "Bloquear telas"), the same ports as on a PC.
class AgentService : Service() {
    private val lock = Any()
    private var tlsServers = emptyList<TlsServer>()
    private val discovery = AgentDiscovery(this)
    private var packageWatcher: PackageWatcher? = null
    private var dnsWatcher: DnsWatcher? = null
    private val wifi by lazy { AgentWifi(this) }
    private var stopWatchingScreen: () -> Unit = {}

    // What a start of the agent made that must end with it (threads that
    // wait, the class folder's timer): ended by closeListeners, so a start
    // that failed, or a service Android made again in the same process,
    // leaves nothing of the old one running.
    private val owned = mutableListOf<() -> Unit>()
    private val main = Handler(Looper.getMainLooper())
    private var stopped = false
    private val stopping = CountDownLatch(1)

    // "Tocar para encontrar": one for the device, its "Parar" screen too.
    private val finder by lazy {
        FindRinger(AndroidRingOutput(this), AndroidRingOutput.timer(), AndroidRingOutput.savedVolume(this), log = { Log.i(TAG, it) })
            .also {
                Finder.ringer = it
                it.recover()
            }
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onCreate() {
        super.onCreate()
        DeviceWord.tablet = CableSetup(File(filesDir, CableSetup.FILE_NAME)).isTablet()
        createChannels()
        ScreenCaptureService.init(this)
        goForeground(STATUS_TEXT)
        keeper(this).created()
        // The Midview gave up the Device Owner (PhoneLeaving): no agent, no
        // watchdog; onStartCommand finishes the leaving. Still the Device
        // Owner, the agent listens: the teachers may erase the phone or try
        // the leaving again (and nothing locks it meanwhile).
        if (PhoneLeaving.ownerGivenUp(this)) return
        AgentWatchdog.arm(this)
        stopWatchingScreen = AgentWatchdog.watchScreen(this)
        wifi.hold()
        // Making the identity the first time takes a moment (an RSA key).
        Thread({ startAgentUntilItRuns() }, "Midview agent start").start()
    }

    // The school phone's locks, again at every start (nothing on a phone
    // that is not the school's Device Owner). Made Device Owner by
    // `dpm set-device-owner`, the app is told (and starts the agent) before
    // it really is one: the locks are tried once more a little later.
    // Applying them twice changes nothing.
    //
    // No intent: Android started the service again after killing the app
    // (START_STICKY). onCreate already put it back in the foreground.
    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent == null) Log.i(TAG, "Agent started again by Android.")
        // Leaving (a process that ended midway, or the uninstall still to be
        // confirmed): finished, never locked again.
        if (PhoneLeaving.isActive(this)) {
            PhoneLeaving.resumeInBackground(this)
            if (PhoneLeaving.ownerGivenUp(this)) return START_NOT_STICKY
            AgentWatchdog.arm(this)
            return START_STICKY
        }
        AgentWatchdog.arm(this)
        AndroidDevicePolicyGateway.lockDown(this)
        // The lock screen's reset token and the teacher's PIN.
        LockScreenKeeper.check(this, starting = true)
        main.removeCallbacks(lockAgain)
        main.postDelayed(lockAgain, LOCK_AGAIN_MILLIS)
        return START_STICKY
    }

    private val lockAgain = Runnable { AndroidDevicePolicyGateway.lockDown(this) }

    override fun onDestroy() {
        // Never left ringing, and the alarm volume as it was.
        finder.stop(FindRinger.Stop.AGENT)
        Finder.ringer = null
        synchronized(lock) {
            stopped = true
            closeListeners()
        }
        stopping.countDown()
        keeper(this).destroyed()
        stopWatchingScreen()
        main.removeCallbacks(lockAgain)
        wifi.release()
        PairingCodeActivity.hide()
        super.onDestroy()
    }

    // A port still held (an agent just stopped) or no storage yet: tried
    // again every little while, as long as the service runs.
    private fun startAgentUntilItRuns() {
        while (true) {
            try {
                startAgent()
                return
            } catch (e: Exception) {
                Log.e(TAG, "Agent could not start; trying again soon", e)
                synchronized(lock) { closeListeners() }
                if (stopping.await(RETRY_MILLIS, TimeUnit.MILLISECONDS)) return
            }
        }
    }

    // Something this start made, ended with the agent (at once if the agent
    // already stopped).
    private fun own(stop: () -> Unit) {
        synchronized(lock) {
            if (stopped) {
                runCatching(stop)
            } else {
                owned += stop
            }
        }
    }

    private fun closeListeners() {
        owned.forEach { runCatching(it) }
        owned.clear()
        packageWatcher?.stop()
        packageWatcher = null
        dnsWatcher?.stop()
        dnsWatcher = null
        tlsServers.forEach { it.close() }
        tlsServers = emptyList()
        discovery.close()
    }

    private fun startAgent() {
        val name = DeviceName.read(this)
        val identity = AgentIdentity(filesDir, name)
        if (identity.replaced) {
            goForeground(REPLACED_TEXT)
        }
        val trusted = TrustedMasters(File(filesDir, TRUSTED_MASTERS_FILE))
        val pairing = PairingFlow(
            identity, trusted,
            showCode = { code, teacher -> showCode(code, teacher) },
            hideCode = { hideCode() },
            deviceName = { DeviceName.read(this) },
        )
        val consent = ScreenCaptureService.consent
        // The app block: kept in the app's storage, applied again now (it
        // holds after a restart, or MIUI ending the app) and whenever an app
        // is installed, updated or removed.
        val installedApps = InstalledApps(this)
        val log: (String, Throwable?) -> Unit = { text, e -> if (e == null) Log.i(TAG, text) else Log.w(TAG, text, e) }
        val suspender = AppSuspender(installedApps, AndroidDevicePolicyGateway(this), log)
        val appBlock = AppBlockStore(File(filesDir, APP_BLOCK_FILE), apply = suspender::apply, log = log)
        // "Otimizar": the ad apps hidden, the apps the school does not use
        // uninstalled (or hidden) and the ad-free DNS, run by itself at
        // the first command of a trusted teacher and repeated by "Otimizar",
        // which also uninstalls the apps someone installed (InstalledAppsSweep);
        // the DNS is tried again when the internet block is freed, and goes
        // back to automatic if the network stops validating it (DnsWatcher).
        val policyGateway = AndroidDevicePolicyGateway(this)
        lateinit var internet: InternetBlock
        val internetBlocked = { internet.isBlocked }
        // The lab panel ("Travar downloads", "Bloqueador de anúncios"): the
        // download block goes in Chrome's configuration with the site block
        // (ChromeConfig), the ad blocker is whether the optimizer turns the
        // ad-free DNS on.
        lateinit var chromeConfig: ChromeConfig
        lateinit var optimizer: Optimizer
        lateinit var screenLock: ScreenLock
        val lab = LabConfigStore(
            File(filesDir, LAB_CONFIG_FILE), policyGateway::isDeviceOwner,
            downloads = { chromeConfig.setDownloadsBlocked(it) },
            adblockChanged = { optimizer.adblockChanged() },
            chromeVersion = ::chromeMajorVersion,
            log = log,
        )
        chromeConfig = ChromeConfig(policyGateway, lab.current.blockDownloads, log)
        optimizer = Optimizer(
            installedApps, policyGateway,
            AdblockDns(policyGateway, AndroidDnsNetwork(this), internetBlocked, log),
            OptimizeStore(File(filesDir, OPTIMIZE_FILE), log),
            internetBlocked, adblockWanted = { lab.adblock }, log = log,
            remover = SilentUninstaller(this),
            tidiesByItself = { CableSetup(File(filesDir, CableSetup.FILE_NAME)).optimizes() },
            tablet = { CableSetup(File(filesDir, CableSetup.FILE_NAME)).isTablet() },
            deviceApps = installedApps,
            homeArranger = androidHomeArranger(this, teacherLocked = { screenLock.locked }, log),
        )
        // The site block: Chrome's policy and the internet block, kept the
        // same way and applied again now. Other browsers are hidden, checked
        // again with every app installed (the package watcher).
        internet = InternetBlock(
            policyGateway, File(filesDir, INTERNET_BLOCK_FILE),
            startVpn = { BlockVpnService.start(this) },
            stopVpn = { BlockVpnService.stop(this) },
            log = log,
            freed = optimizer::internetFreed,
        )
        val sites = SiteBlockStore(File(filesDir, SITE_BLOCK_FILE), apply = SitePolicy(chromeConfig, internet, log)::apply, log = log)
        // Chrome's configuration, with the site block and the download block.
        sites.reapply()
        // The app block, before any port opens (and whether or not one can):
        // also lets go of apps a "Fechar programas" cut short left suspended
        // (the block lifts every suspension of the agent's that is not its own).
        appBlock.reapply()
        val otherBrowsers = OtherBrowsers(installedApps, policyGateway, File(filesDir, HIDDEN_BROWSERS_FILE), log)
        // "Atualizar celulares": the agent's next version comes over the
        // network and installs itself. The attempt a restart cut short, or
        // the one that installed this version, is closed here; the APK's
        // fingerprint is worked out in the background.
        val updater = ApkUpdater(
            ApkUpdateStore(File(filesDir, ApkUpdater.ATTEMPT_FILE), log),
            ApkUpload(File(filesDir, ApkUpdater.UPLOAD_FOLDER)),
            ApkFingerprint { ApkFingerprint.of(File(applicationInfo.sourceDir)) },
            PackageApkReader(this),
            SelfInstaller(this),
            isDeviceOwner = policyGateway::isDeviceOwner,
            freeBytes = { filesDir.usableSpace },
            log = log,
        )
        val lockScreen = LockScreenKeeper.get(this)
        lateinit var closer: AppCloser
        lateinit var programs: TeacherPrograms
        // A closing asked for under the lock is done when it goes, and the
        // teacher's messages and conversations, sites and apps come up then.
        screenLock = ScreenLock(
            show = { LockActivity.show(this) },
            hide = {
                LockActivity.hide()
                closer.unlocked()
                TeacherTalk.unlocked()
                programs.launch.unlocked()
            },
        )
        // "Abrir site", "Abrir programa", "Instalar programa", "Desinstalar programa".
        programs = TeacherPrograms(
            this, { screenLock.locked }, internetBlocked, { sites.current.domains }, installedApps::protected,
            appBlock::reapply, policyGateway::isDeviceOwner, log, hideBrowsers = otherBrowsers::apply,
        )
        own(programs::close)
        // "Fechar programas": the home screen in front, the student's apps
        // closed by suspending them for a moment, and the app block applied
        // again; under the teacher's lock screen, once it goes.
        closer = AppCloser(
            suspender, policyGateway, packageName,
            reapplyBlock = appBlock::reapply,
            isScreenLocked = { screenLock.locked },
            goHome = {
                // As on a PC, the teacher's messages close with the apps.
                TeacherTalk.closeMessages()
                startActivity(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_HOME).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            },
            killBackground = { getSystemService(ActivityManager::class.java).killBackgroundProcesses(it) },
            log = log,
        )
        val countdown = closeCountdown(closer, log, ::own)
        val power = powerCountdown(log, ::own)
        // "Agendar": the screen off at the teacher's shutdown time, by the same countdown.
        val powerSchedule = scheduledScreenOff(power, log, ::own)
        val classFolder = AgentClassFolder(this, log, ::own)
        // The Wi-Fi, the accounts and USB debugging locked again right when
        // their free time ends (the watchdog is the fallback, also for a phone asleep then).
        fun relockOnTime(free: TimedFree) {
            val relock = Runnable { SchoolNetwork.check(this) }
            own(
                free.follow { end ->
                    main.removeCallbacks(relock)
                    if (end != null) main.postDelayed(relock, (end - System.currentTimeMillis()).coerceAtLeast(0) + RELOCK_MARGIN_MILLIS)
                },
            )
            own { main.removeCallbacks(relock) }
        }
        relockOnTime(SchoolNetwork.network(this))
        relockOnTime(SchoolNetwork.accounts(this))
        relockOnTime(SchoolNetwork.debugging(this))
        // "Sair das contas do Chrome": Chrome's policies written again after.
        val chromeClear = ChromeDataClear(
            policyGateway::isDeviceOwner, policyGateway.sdkInt, installedApps::isChromeInstalled,
            clear = policyGateway::clearApplicationUserData,
            reapplyPolicy = { sites.reapply() },
            log = log,
        )
        val commands = CommandHandler(
            trusted, pairing, consent, appBlock, sites, optimizer, updater, policyGateway,
            log = log, screenPin = lockScreen::setTeacherPin, closeApps = countdown::request, power = power::request,
            freeNetwork = SchoolNetwork.network(this)::handle, adminPassword = SchoolNetwork.admin(this)::setPassword,
            freeAccounts = SchoolNetwork.accounts(this)::handle, clearChrome = chromeClear::handle,
            freeDebugging = SchoolNetwork.debugging(this)::handle,
            powerSchedule = powerSchedule::handle,
            // "Desfazer e tirar o Midview" (PhoneLeave).
            isLeaving = { PhoneLeaving.isActive(this) },
            ownerGivenUp = { PhoneLeaving.ownerGivenUp(this) },
            leave = { PhoneLeaving.teacherAsked(this, it) },
            finishLeaving = { PhoneLeaving.get(this).finish() },
            wallpaper = TeacherWallpaper(
                AndroidWallpaper(this), policyGateway::isDeviceOwner, log,
                showPickers = { show -> TeacherWallpaper.PICKERS.forEach { policyGateway.setApplicationHidden(it, !show) } },
                teacherScreens = TeacherWallpaperScreens(File(filesDir, TEACHER_WALLPAPER_FILE)),
            )::handle,
            showMessage = { TeacherTalk.messages?.receive(it) ?: (false to CommandResult.NOT_ON_PHONE) },
            findPhone = finder::handle,
            chat = { channel -> TeacherTalk.chats?.let { ChatHandler(channel, it).run() } },
            // "Enviar arquivo" and "Recolher arquivos": Download/Midview.
            files = TeacherFiles.handler(this, isLocked = { screenLock.locked }),
            openWebsite = programs.launch::openWebsite, openApp = programs.launch::openApp, installs = programs.installs,
            lab = lab,
            classLesson = classFolder.lessons,
            listApps = installedApps::list,
        )
        val frames = ScreenCaptureService.frames
        val picture = ThumbnailPicture(
            consent, frames,
            status = { text, width, height -> StatusImage.render(width, height, DeviceName.read(this), text) },
            jpeg = BitmapJpeg::thumbnail,
        )
        val policy = AndroidDevicePolicyGateway(this)
        val thumbnails = ThumbnailHandler(
            trusted,
            render = picture::render,
            teacherConnected = consent::teacherConnected,
            teacherLooking = consent::teacherLooking,
            stream = {
                // "Controlar" through the accessibility service; under the teacher's lock, never out of it.
                ScreenStreamHandler(
                    it, frames, FrameCredit(), CaptureCadence(), BitmapJpeg,
                    control = AndroidControlTarget(isLocked = { screenLock.locked }),
                ).run()
            },
            lockScreen = { LockScreenHandler(it, screenLock, isDeviceOwner = policy::canLockScreen).run() },
            classFolder = ClassFolderHandler(classFolder.folder)::serve,
            wakeScreen = { ScreenWake.wake(this) },
        )
        val otherNotifications = otherAppsNotifications(log)
        NotificationSweeper.wake(this)
        val responder = DiscoveryResponder(pairing, identity.thumbprint) { DeviceName.read(this) }

        synchronized(lock) {
            if (stopped) return
            // "Mensagem" and "Bate-papo": never over the teacher's lock
            // screen. Only by a start that still runs: an old one, of a
            // service Android already made again, never takes them over.
            TeacherTalk.start(this, isLocked = { screenLock.locked })
            val agentServer = TlsServer(identity, AGENT_PORT, isTrusted = trusted::isTrusted) { commands.handle(it) }
            val sessionServer = TlsServer(identity, SESSION_PORT, isTrusted = trusted::isTrusted) { thumbnails.handle(it) }
            tlsServers = listOf(agentServer, sessionServer)
            packageWatcher = PackageWatcher(this) {
                appBlock.reapply()
                otherBrowsers.apply()
                otherNotifications.apply()
            }.also { it.start() }
            dnsWatcher = DnsWatcher(this, optimizer, log).also { it.start() }
            classFolder.startLooking()
            agentServer.start()
            sessionServer.start()
            discovery.start(responder)
        }
        Log.i(TAG, "Agent listening as $name (${identity.thumbprint}).")
    }

    // Chrome's major version ("126.0.6478.71" -> 126); null without Chrome.
    private fun chromeMajorVersion(): Int? =
        try {
            packageManager.getPackageInfo(ChromePolicy.PACKAGE, 0).versionName?.substringBefore('.')?.toIntOrNull()
        } catch (e: Exception) {
            null
        }

    // Starts the agent after the phone restarts (after the app is updated:
    // PackageReplacedReceiver).
    class StartAtBoot : BroadcastReceiver() {
        override fun onReceive(context: Context, intent: Intent) {
            if (intent.action == Intent.ACTION_BOOT_COMPLETED) {
                start(context)
            }
        }
    }

    companion object {
        // ConnectionClient.AgentPort and ConnectionClient.SessionPort.
        const val AGENT_PORT = 28900
        const val SESSION_PORT = 5901

        const val STATUS_TEXT = "Celular da escola, gerenciado pelo Midview"
        const val REPLACED_TEXT =
            "Celular da escola, gerenciado pelo Midview. A identificação deste celular foi refeita: os professores precisam parear de novo."

        private const val TAG = "Midview"
        private const val RETRY_MILLIS = 30_000L
        private const val LOCK_AGAIN_MILLIS = 3_000L
        private const val RELOCK_MARGIN_MILLIS = 250L

        private const val APP_BLOCK_FILE = "app-block.bin"
        private const val SITE_BLOCK_FILE = "site-block.txt"
        const val INTERNET_BLOCK_FILE = "internet-block.txt"
        private const val HIDDEN_BROWSERS_FILE = "hidden-browsers.txt"
        private const val OPTIMIZE_FILE = "optimize.txt"
        private const val TEACHER_WALLPAPER_FILE = "teacher-wallpaper.txt"
        private const val LAB_CONFIG_FILE = "lab-config.bin"

        fun start(context: Context) {
            context.startForegroundService(Intent(context, AgentService::class.java))
        }

        @Volatile private var keeper: AgentKeeper? = null

        private fun keeper(context: Context): AgentKeeper =
            keeper ?: synchronized(this) {
                keeper ?: AgentKeeper { start(context.applicationContext) }.also { keeper = it }
            }

        // Starts the agent unless it already runs in this process (the
        // watchdog and every start of the process). Never fails its caller:
        // a start Android refuses is logged and tried at the next check.
        fun ensureRunning(context: Context, reason: String) {
            try {
                if (keeper(context).ensureRunning()) Log.i(TAG, "Agent started ($reason).")
            } catch (e: RuntimeException) {
                Log.e(TAG, "Agent could not be started ($reason)", e)
            }
        }
    }
}

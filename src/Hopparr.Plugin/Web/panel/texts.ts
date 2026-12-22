import type { RefusalReason, RequestStatus } from '../api';
import { language } from '../texts';
import type { ErrorCode, FailureReason, ImportFailure, LibraryFileKind, LibraryView, RejectionReason, SiteView, UserLimitMode } from './api';

export type Tab = 'requests' | 'search' | 'library' | 'profile' | 'users' | 'settings';
export type Connection = 'Connected' | 'WrongSecret' | 'Unreachable';

interface Texts {
    tabs: Record<Tab, string>;
    unavailable: string;
    unexpectedError: string;
    errors: Record<ErrorCode, string>;
    refusals: Record<RefusalReason, string>;
    save: string;
    saved: string;
    remove: string;
    moveUp: string;
    moveDown: string;
    scriptMissing: string;

    needsYou: string;
    inProgress: string;
    finished: string;
    noRequests: string;
    statuses: Record<RequestStatus, string>;
    failures: Record<FailureReason, string>;
    importFailures: Record<ImportFailure, string>;
    requestedBy: string;
    replaces: string;
    approve: string;
    deny: string;
    searchManually: string;

    movieTitle: string;
    find: string;
    noMovies: string;
    showReleases: string;
    searchingSite: string;
    noReleases: string;
    acceptable: string;
    rejected: string;
    rejections: Record<RejectionReason, string>;
    seeders: string;
    audio: string;
    subtitles: string;
    unknownLanguages: string;
    download: string;
    downloadAnyway: string;
    downloadStarted: string;

    fileKinds: Record<LibraryFileKind, string>;
    previous: string;
    next: string;
    emptyLibrary: string;
    noLibraryMovies: string;
    replace: string;
    replaceHelp: string;
    backToList: string;
    delete: string;
    cancel: string;
    close: string;
    back: string;
    filesDeleted: string;
    targetStays: string;
    targetGone: string;
    realFileWarning: string;
    torrentsWithFile: string;
    mustSeed: string;
    seededEnough: string;
    seedingNote: string;
    otherLinks: string;
    onlyLibrary: string;
    withTorrents: string;
    reallyDelete: string;
    lossWarning: string;
    torrentsDeleted: string;
    libraryDeleted: string;
    deleteAll: string;
    deleted: string;
    leftBehind: string;

    qualities: string;
    qualitiesHelp: string;
    addQuality: string;
    minSize: string;
    maxSize: string;
    lastResort: string;
    languages: string;
    languagesHelp: string;
    addTier: string;
    addLanguage: string;
    original: string;
    anyLanguage: string;
    otherRules: string;
    minSeeders: string;
    preferredWords: string;
    preferredWordsHelp: string;
    blockedWords: string;
    blockedWordsHelp: string;

    limit: string;
    globalLimit: string;
    globalLimitHelp: string;
    noLimit: string;
    limited: string;
    movies: string;
    days: string;
    limitModes: Record<UserLimitMode, string>;
    administrator: string;

    connection: string;
    containerUrl: string;
    containerUrlHelp: string;
    secret: string;
    secretHelp: string;
    testConnection: string;
    connections: Record<Connection, string>;
    siteStatuses: Record<SiteView['status'], string>;
    credentialsMissing: string;
    userName: string;
    password: string;
    passwordHelp: string;
    webhookSet: string;
    twoFactorCode: string;
    twoFactorHelp: string;
    siteLogin: string;
    logIn: string;
    loggedIn: string;
    webhook: string;
    webhookMissing: string;
    sendTest: string;
    removeWebhook: string;
    testSent: string;
    automaticSearch: string;
    retryHours: string;
    retryHoursHelp: string;
    library: string;
    libraryStatuses: Record<LibraryView['status'], string>;
    checkAgain: string;
}

const english: Texts = {
    tabs: { requests: 'Requests', search: 'Manual search', library: 'Movies', profile: 'Quality', users: 'Users', settings: 'Settings' },
    unavailable: 'The Hopparr container can\'t be reached.',
    unexpectedError: 'Something unexpected went wrong. The Hopparr container\'s log may say more.',
    errors: {
        InvalidInput: 'Something you entered isn\'t valid.',
        MovieNotFound: 'TMDB doesn\'t know this movie.',
        RequestNotFound: 'This request no longer exists.',
        MovieNotIdentified: 'Jellyfin doesn\'t know which movie this is. Identify it there first: open the movie, then choose "Identify" in its menu.',
        WrongStatus: 'The request has moved on, so this isn\'t possible now.',
        SiteLoginRequired: 'nCore needs a new login first. You can do that under Settings.',
        SiteCredentialsMissing: 'Save the nCore user name and password first.',
        SiteLoginRejected: 'nCore refused the login: wrong user name, password or 2FA code.',
        SiteLayoutChanged: 'nCore answered with an unexpected page. The site has probably changed.',
        DiscordWebhookMissing: 'Save a Discord webhook first.',
        LibraryFileUntouchable: 'Hopparr can\'t replace or delete this file.',
        LibraryChanged: 'Nothing was deleted, because something has changed since. This is how things are now; check it again.',
        LibraryNotWritable: 'Some files could not be deleted, probably because of missing permissions. The movie is still listed.',
        ServiceUnavailable: 'A service Hopparr depends on isn\'t answering. Try again later.',
    },
    refusals: {
        NotReleased: 'This movie isn\'t released yet.',
        AlreadyInLibrary: 'This movie is already in the library.',
        UserBlocked: 'This user can\'t request movies.',
    },
    save: 'Save',
    saved: 'Saved.',
    remove: 'Remove',
    moveUp: 'Move up',
    moveDown: 'Move down',
    scriptMissing: 'Hopparr\'s script is not loaded in this page, so users see nothing of it. Check that the File Transformation plugin is installed and active, restart Jellyfin, then reload this page.',

    needsYou: 'Needs you',
    inProgress: 'In progress',
    finished: 'Finished',
    noRequests: 'Nobody has requested anything yet.',
    statuses: {
        WaitingForApproval: 'Waiting for approval',
        Searching: 'Searching',
        NotFound: 'No suitable release found, still looking',
        Downloading: 'Downloading',
        Importing: 'Adding to the library',
        Ready: 'In the library',
        Failed: 'Failed',
        Denied: 'Denied',
    },
    failures: {
        QBittorrentRefused: 'qBittorrent refuses the torrent or the API key.',
        TorrentMissing: 'The torrent is no longer in qBittorrent.',
        TorrentBroken: 'qBittorrent reports an error or missing files.',
        ImportFailed: 'The movie could not be added to the library.',
        Unexpected: 'An unexpected error.',
    },
    importFailures: {
        ContentMissing: 'Hopparr can\'t see the download. The downloads folder is probably not mounted at the same path in both containers.',
        NoVideo: 'There is no video in the download.',
        SeveralVideos: 'The download has several videos, so it\'s unclear which one is the movie.',
        RarArchive: 'The download is packed in RAR files.',
        DiscFolder: 'The download is a disc folder, not a single video.',
        DiscImage: 'The download is a disc image, not a single video.',
        AlreadyInLibrary: 'The library already has other files for this movie.',
        LinkedFolder: 'The movie\'s folder in the library is itself a link, so Hopparr doesn\'t touch it.',
        FileSystem: 'Disk error: missing permissions or a full disk, for example.',
    },
    requestedBy: 'Requested by:',
    replaces: 'Replaces:',
    approve: 'Approve',
    deny: 'Deny',
    searchManually: 'Search manually',

    movieTitle: 'Movie title',
    find: 'Search',
    noMovies: 'No released movie outside the library has this title.',
    showReleases: 'Show releases',
    searchingSite: 'Searching nCore…',
    noReleases: 'nCore has no release of this movie.',
    acceptable: 'Hopparr could pick these',
    rejected: 'Hopparr would not pick these',
    rejections: {
        WrongMovie: 'different movie',
        ExtrasOnly: 'extras only',
        QualityUnknown: 'unknown quality',
        QualityNotAllowed: 'quality not in the profile',
        TooSmall: 'too small',
        TooLarge: 'too large',
        TooFewSeeders: 'too few seeders',
        BlockedWord: 'blocked word',
        LanguageNotAccepted: 'language not accepted',
    },
    seeders: 'Seeders:',
    audio: 'Audio:',
    subtitles: 'Subtitles:',
    unknownLanguages: 'unknown',
    download: 'Download',
    downloadAnyway: 'Download anyway?',
    downloadStarted: 'Download started.',

    fileKinds: {
        Link: 'Link to a download',
        BrokenLink: 'Broken link: the downloaded file is gone, so this can\'t be played',
        RealFile: 'Real file in the library',
        Missing: 'There is no file here any more; Jellyfin drops it at its next scan',
        OutsideLibrary: 'Outside Hopparr\'s library folder, so Hopparr leaves it alone',
        InLinkedFolder: 'Its folder is itself a link to a download, so Hopparr leaves it alone',
        Folder: 'DVD or Blu-ray folder, which Hopparr can\'t replace or delete',
    },
    previous: 'Previous',
    next: 'Next',
    emptyLibrary: 'Jellyfin has no movies yet.',
    noLibraryMovies: 'No movie in the library has this title.',
    replace: 'Replace',
    replaceHelp: 'The old file stays playable until the new one is there.',
    backToList: 'Back to the movies',
    delete: 'Delete',
    cancel: 'Cancel',
    close: 'Close',
    back: 'Back',
    filesDeleted: 'Deleted from the library:',
    targetStays: 'The downloaded file stays:',
    targetGone: 'The downloaded file is already gone:',
    realFileWarning: 'This is the movie itself, not a link to a download. If you delete it, the data is lost for good.',
    torrentsWithFile: 'Torrents that contain this file:',
    mustSeed: 'still has to seed for',
    seededEnough: 'has seeded long enough',
    seedingNote: 'The seeding time follows nCore\'s rules, so it means nothing for torrents from elsewhere.',
    otherLinks: 'If you delete the torrent, these library links go too, because they would stop working:',
    onlyLibrary: 'Only from the library',
    withTorrents: 'Also the torrent and its files',
    reallyDelete: 'Really delete all of this?',
    lossWarning: 'The downloaded files are lost for good, and seeding stops.',
    torrentsDeleted: 'Torrents, with all their files:',
    libraryDeleted: 'From the library:',
    deleteAll: 'Delete all of this',
    deleted: 'Deleted',
    leftBehind: 'Left in the folder:',

    qualities: 'Qualities, best first',
    qualitiesHelp: 'Hopparr picks only the qualities listed here. An empty size means no limit. Up to the last resort size, a release is picked only when nothing smaller fits.',
    addQuality: 'Add a quality…',
    minSize: 'Min. GiB',
    maxSize: 'Max. GiB',
    lastResort: 'Last resort GiB',
    languages: 'Languages, best first',
    languagesHelp: 'A release must have every language of a line. One that fits no line is not picked.',
    addTier: 'Add a line',
    addLanguage: 'Add…',
    original: 'original language',
    anyLanguage: 'any',
    otherRules: 'Other rules',
    minSeeders: 'Minimum seeders',
    preferredWords: 'Preferred words',
    preferredWordsHelp: 'One word or phrase per line. Decides between otherwise equal releases.',
    blockedWords: 'Blocked words',
    blockedWordsHelp: 'One word or phrase per line. A release with any of them is never picked.',

    limit: 'Limit',
    globalLimit: 'Global limit',
    globalLimitHelp: 'For everyone without a setting of their own. Requests over the limit wait for your approval.',
    noLimit: 'No limit',
    limited: 'Limited',
    movies: 'Movies',
    days: 'In how many days',
    limitModes: { Global: 'Global limit', Custom: 'Own limit', Unlimited: 'No limit', Blocked: 'Can\'t request' },
    administrator: 'Administrator, no limit applies',

    connection: 'Connection',
    containerUrl: 'Container URL',
    containerUrlHelp: 'The address where Jellyfin reaches the Hopparr container, for example http://hopparr:8080',
    secret: 'Shared secret',
    secretHelp: 'Must be the same as the secret set for the container.',
    testConnection: 'Test connection',
    connections: {
        Connected: 'Connected.',
        WrongSecret: 'The container answered, but the shared secret is wrong.',
        Unreachable: 'The container can\'t be reached at this address.',
    },
    siteStatuses: {
        Ok: 'Logged in.',
        LoginRequired: 'nCore needs a new login. Searches wait until then.',
        LayoutChanged: 'nCore answered with an unexpected page. The site has probably changed, so searches don\'t work.',
    },
    credentialsMissing: 'The nCore user name and password are not set.',
    userName: 'User name',
    password: 'Password',
    passwordHelp: 'The saved password is never shown. To change the login, enter both again.',
    twoFactorCode: '2FA code',
    twoFactorHelp: 'Leave it empty if the account has no two-factor authentication.',
    siteLogin: 'nCore login',
    logIn: 'Log in',
    loggedIn: 'Logged in to nCore.',
    webhook: 'Webhook address',
    webhookSet: 'A webhook is set. Its address is never shown; enter a new one to replace it.',
    webhookMissing: 'No Discord webhook is set, so you get no alerts.',
    sendTest: 'Send a test message',
    removeWebhook: 'Remove the webhook',
    testSent: 'Test message sent.',
    automaticSearch: 'Automatic search',
    retryHours: 'Search again after this many hours',
    retryHoursHelp: 'For movies with no suitable release yet.',
    library: 'Library',
    libraryStatuses: {
        Ok: 'Downloads can be linked into the library.',
        Missing: 'The downloads or the library folder is missing in the container.',
        DownloadsNotReadable: 'Hopparr can\'t read the downloads folder.',
        CannotLink: 'Hopparr can\'t create links in the library folder.',
    },
    checkAgain: 'Check again',
};

const hungarian: Texts = {
    tabs: { requests: 'Kérések', search: 'Kézi keresés', library: 'Filmek', profile: 'Minőség', users: 'Felhasználók', settings: 'Beállítások' },
    unavailable: 'A Hopparr konténer nem érhető el.',
    unexpectedError: 'Váratlan hiba történt. A Hopparr konténer naplójában lehet több részlet.',
    errors: {
        InvalidInput: 'Valamelyik megadott érték nem érvényes.',
        MovieNotFound: 'A TMDB nem ismeri ezt a filmet.',
        RequestNotFound: 'Ez a kérés már nem létezik.',
        MovieNotIdentified: 'A Jellyfin nem tudja, melyik film ez. Előbb ott azonosítsd: nyisd meg a filmet, és a menüjében válaszd az „Azonosítás” pontot.',
        WrongStatus: 'A kérés közben továbblépett, ezért ez most nem lehetséges.',
        SiteLoginRequired: 'Előbb újra be kell jelentkezni az nCore-ra. Ezt a Beállításoknál teheted meg.',
        SiteCredentialsMissing: 'Előbb mentsd el az nCore felhasználónevet és jelszót.',
        SiteLoginRejected: 'Az nCore elutasította a belépést: hibás a felhasználónév, a jelszó vagy a 2FA kód.',
        SiteLayoutChanged: 'Az nCore váratlan oldallal válaszolt. Valószínűleg megváltozott.',
        DiscordWebhookMissing: 'Előbb mentsd el a Discord webhookot.',
        LibraryFileUntouchable: 'Ezt a fájlt a Hopparr nem tudja lecserélni vagy törölni.',
        LibraryChanged: 'Semmi nem törlődött, mert közben megváltozott valami. Ez a mostani helyzet, nézd át újra.',
        LibraryNotWritable: 'Néhány fájlt nem sikerült törölni, valószínűleg hiányzó jogosultság miatt. A film továbbra is a listában van.',
        ServiceUnavailable: 'Nem válaszol egy szolgáltatás, amelyre a Hopparrnak szüksége van. Próbáld újra később.',
    },
    refusals: {
        NotReleased: 'Ez a film még nem jelent meg.',
        AlreadyInLibrary: 'Ez a film már a könyvtárban van.',
        UserBlocked: 'Ez a felhasználó nem kérhet filmeket.',
    },
    save: 'Mentés',
    saved: 'Elmentve.',
    remove: 'Törlés',
    moveUp: 'Feljebb',
    moveDown: 'Lejjebb',
    scriptMissing: 'A Hopparr szkriptje nem töltődött be ezen az oldalon, így a felhasználók semmit sem látnak belőle. Nézd meg, hogy a File Transformation bővítmény telepítve van-e és aktív-e, indítsd újra a Jellyfint, majd töltsd újra ezt az oldalt.',

    needsYou: 'Rád vár',
    inProgress: 'Folyamatban',
    finished: 'Lezárva',
    noRequests: 'Még senki nem kért semmit.',
    statuses: {
        WaitingForApproval: 'Jóváhagyásra vár',
        Searching: 'Keresés folyamatban',
        NotFound: 'Nincs megfelelő kiadás, tovább keresem',
        Downloading: 'Letöltés folyamatban',
        Importing: 'Mindjárt a könyvtárban',
        Ready: 'A könyvtárban van',
        Failed: 'Nem sikerült',
        Denied: 'Elutasítva',
    },
    failures: {
        QBittorrentRefused: 'A qBittorrent nem fogadja el a torrentet vagy az API-kulcsot.',
        TorrentMissing: 'A torrent már nincs a qBittorrentben.',
        TorrentBroken: 'A qBittorrent hibát jelez, vagy hiányoznak a fájlok.',
        ImportFailed: 'A filmet nem sikerült a könyvtárba tenni.',
        Unexpected: 'Váratlan hiba.',
    },
    importFailures: {
        ContentMissing: 'A Hopparr nem látja a letöltést. A letöltések mappája valószínűleg nem ugyanazon az útvonalon van csatolva a két konténerben.',
        NoVideo: 'Nincs videó a letöltésben.',
        SeveralVideos: 'Több videó van a letöltésben, nem egyértelmű, melyik a film.',
        RarArchive: 'A letöltés RAR fájlokba van csomagolva.',
        DiscFolder: 'A letöltés egy lemez mappája, nem egyetlen videó.',
        DiscImage: 'A letöltés egy lemezkép, nem egyetlen videó.',
        AlreadyInLibrary: 'A könyvtárban már vannak más fájlok ehhez a filmhez.',
        LinkedFolder: 'A film mappája a könyvtárban maga is egy link, ezért a Hopparr nem nyúl hozzá.',
        FileSystem: 'Lemezhiba, például hiányzó jogosultság vagy betelt lemez.',
    },
    requestedBy: 'Kérte:',
    replaces: 'Ezt cseréli le:',
    approve: 'Jóváhagyás',
    deny: 'Elutasítás',
    searchManually: 'Kézi keresés',

    movieTitle: 'Film címe',
    find: 'Keresés',
    noMovies: 'Nincs ilyen című megjelent film, ami még ne lenne a könyvtárban.',
    showReleases: 'Kiadások',
    searchingSite: 'Keresés az nCore-on…',
    noReleases: 'Ebből a filmből nincs kiadás az nCore-on.',
    acceptable: 'Ezek közül választana a Hopparr',
    rejected: 'Ezeket nem választaná a Hopparr',
    rejections: {
        WrongMovie: 'másik film',
        ExtrasOnly: 'csak extrák',
        QualityUnknown: 'ismeretlen minőség',
        QualityNotAllowed: 'a profilban nem szereplő minőség',
        TooSmall: 'túl kicsi',
        TooLarge: 'túl nagy',
        TooFewSeeders: 'kevés seeder',
        BlockedWord: 'tiltott szó',
        LanguageNotAccepted: 'nem megfelelő nyelv',
    },
    seeders: 'Seederek:',
    audio: 'Hang:',
    subtitles: 'Felirat:',
    unknownLanguages: 'ismeretlen',
    download: 'Letöltés',
    downloadAnyway: 'Biztosan letöltöd?',
    downloadStarted: 'A letöltés elindult.',

    fileKinds: {
        Link: 'Letöltésre mutató link',
        BrokenLink: 'Hibás link: a letöltött fájl már nincs meg, ezért nem játszható le',
        RealFile: 'Valódi fájl a könyvtárban',
        Missing: 'Itt már nincs fájl; a Jellyfin a következő átvizsgáláskor kiveszi',
        OutsideLibrary: 'A Hopparr könyvtármappáján kívül van, ezért nem nyúl hozzá',
        InLinkedFolder: 'A mappája maga is egy letöltésre mutató link, ezért a Hopparr nem nyúl hozzá',
        Folder: 'DVD- vagy Blu-ray-mappa, ezt a Hopparr nem tudja lecserélni vagy törölni',
    },
    previous: 'Előző',
    next: 'Következő',
    emptyLibrary: 'A Jellyfinben még nincs film.',
    noLibraryMovies: 'Nincs ilyen című film a könyvtárban.',
    replace: 'Csere',
    replaceHelp: 'A régi fájl addig lejátszható marad, amíg az új meg nem érkezik.',
    backToList: 'Vissza a filmekhez',
    delete: 'Törlés',
    cancel: 'Mégse',
    close: 'Bezárás',
    back: 'Vissza',
    filesDeleted: 'Ez törlődik a könyvtárból:',
    targetStays: 'A letöltött fájl megmarad:',
    targetGone: 'A letöltött fájl már nincs meg:',
    realFileWarning: 'Ez maga a film, nem egy letöltésre mutató link. Ha törlöd, az adat végleg elvész.',
    torrentsWithFile: 'Ezt a fájlt tartalmazó torrentek:',
    mustSeed: 'még ennyit kell seedelni:',
    seededEnough: 'eleget seedelt',
    seedingNote: 'A seedelési idő az nCore szabályai szerint értendő, máshonnan származó torrentnél nem jelent semmit.',
    otherLinks: 'Ha a torrentet is törlöd, ezek a linkek is törlődnek a könyvtárból, mert már nem működnének:',
    onlyLibrary: 'Csak a könyvtárból',
    withTorrents: 'A torrentet és a fájljait is',
    reallyDelete: 'Biztosan törlöd mindezt?',
    lossWarning: 'A letöltött fájlok végleg elvesznek, és a seedelés leáll.',
    torrentsDeleted: 'Torrentek, az összes fájljukkal:',
    libraryDeleted: 'A könyvtárból:',
    deleteAll: 'Törlöm mindezt',
    deleted: 'Törölve',
    leftBehind: 'A mappában maradt:',

    qualities: 'Minőségek, a legjobb elöl',
    qualitiesHelp: 'A Hopparr csak az itt felsorolt minőségekből választ. Az üres méret azt jelenti, hogy nincs korlát. A végső méretig csak akkor választ kiadást, ha kisebb nem felel meg.',
    addQuality: 'Minőség hozzáadása…',
    minSize: 'Min. GiB',
    maxSize: 'Max. GiB',
    lastResort: 'Végső GiB',
    languages: 'Nyelvek, a legjobb elöl',
    languagesHelp: 'Egy kiadásban a sor minden nyelvének meg kell lennie. Amelyik egyik sorba sem illik, azt nem választja.',
    addTier: 'Új sor',
    addLanguage: 'Hozzáadás…',
    original: 'eredeti nyelv',
    anyLanguage: 'bármilyen',
    otherRules: 'További szabályok',
    minSeeders: 'Legalább ennyi seeder',
    preferredWords: 'Előnyben részesített szavak',
    preferredWordsHelp: 'Soronként egy szó vagy kifejezés. Az egyébként egyforma kiadások között dönt.',
    blockedWords: 'Tiltott szavak',
    blockedWordsHelp: 'Soronként egy szó vagy kifejezés. Amelyik kiadásban szerepel, azt sosem választja.',

    limit: 'Korlát',
    globalLimit: 'Általános korlát',
    globalLimitHelp: 'Mindenkire vonatkozik, akinek nincs saját beállítása. A korlát feletti kérések a jóváhagyásodra várnak.',
    noLimit: 'Nincs korlát',
    limited: 'Korlátozott',
    movies: 'Film',
    days: 'Hány nap alatt',
    limitModes: { Global: 'Általános korlát', Custom: 'Saját korlát', Unlimited: 'Nincs korlát', Blocked: 'Nem kérhet' },
    administrator: 'Rendszergazda, nem vonatkozik rá korlát',

    connection: 'Kapcsolat',
    containerUrl: 'A konténer címe',
    containerUrlHelp: 'Ezen a címen éri el a Jellyfin a Hopparr konténert, például http://hopparr:8080',
    secret: 'Közös titok',
    secretHelp: 'Ugyanaz legyen, mint amit a konténernél megadtál.',
    testConnection: 'Kapcsolat tesztelése',
    connections: {
        Connected: 'A kapcsolat rendben.',
        WrongSecret: 'A konténer válaszolt, de a közös titok hibás.',
        Unreachable: 'A konténer nem érhető el ezen a címen.',
    },
    siteStatuses: {
        Ok: 'Bejelentkezve.',
        LoginRequired: 'Újra be kell jelentkezni az nCore-ra. Addig a keresések várnak.',
        LayoutChanged: 'Az nCore váratlan oldallal válaszolt. Valószínűleg megváltozott, ezért a keresés nem működik.',
    },
    credentialsMissing: 'Nincs megadva az nCore felhasználónév és jelszó.',
    userName: 'Felhasználónév',
    password: 'Jelszó',
    passwordHelp: 'Az elmentett jelszó sosem látszik. A módosításhoz mindkettőt add meg újra.',
    twoFactorCode: '2FA kód',
    twoFactorHelp: 'Hagyd üresen, ha a fiókban nincs kétlépcsős azonosítás.',
    siteLogin: 'nCore belépés',
    logIn: 'Belépés',
    loggedIn: 'Sikerült belépni az nCore-ra.',
    webhook: 'Webhook címe',
    webhookSet: 'Van megadva webhook. A címe sosem látszik; ha cserélnéd, add meg az újat.',
    webhookMissing: 'Nincs megadva Discord webhook, ezért nem kapsz értesítést.',
    sendTest: 'Próbaüzenet küldése',
    removeWebhook: 'Webhook törlése',
    testSent: 'A próbaüzenet elment.',
    automaticSearch: 'Automatikus keresés',
    retryHours: 'Ennyi óra múlva keres újra',
    retryHoursHelp: 'Azoknál a filmeknél, amelyekből még nincs megfelelő kiadás.',
    library: 'Könyvtár',
    libraryStatuses: {
        Ok: 'A letöltések belinkelhetők a könyvtárba.',
        Missing: 'A letöltések vagy a könyvtár mappája hiányzik a konténerben.',
        DownloadsNotReadable: 'A Hopparr nem tudja olvasni a letöltések mappáját.',
        CannotLink: 'A Hopparr nem tud linket létrehozni a könyvtár mappájában.',
    },
    checkAgain: 'Újraellenőrzés',
};

export const texts = () => language() === 'hu' ? hungarian : english;

import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// The signing key is never in the repository. key.properties has storeFile, storePassword, keyAlias and keyPassword.
val key = Properties().apply { rootProject.file("key.properties").takeIf { it.exists() }?.inputStream()?.use { load(it) } }

// CipherSeal, whose source is private. Without it the program is complete, and only its screen is missing.
val seal: String? = System.getenv("NETSURFER_SEAL")?.takeIf { it.isNotEmpty() }

android {
    namespace = "com.netsurferbrowser.app"
    compileSdk = 36
    defaultConfig {
        applicationId = "com.netsurferbrowser.app"
        minSdk = 26
        targetSdk = 36
        versionCode = 3
        versionName = "4.4.0"
        buildConfigField("boolean", "SEAL", "${seal != null}")
        manifestPlaceholders["seal"] = seal != null
    }
    buildFeatures { buildConfig = true }
    signingConfigs {
        if (key.isNotEmpty()) create("release") {
            storeFile = file(key.getProperty("storeFile"))
            storePassword = key.getProperty("storePassword")
            keyAlias = key.getProperty("keyAlias")
            keyPassword = key.getProperty("keyPassword")
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"))
            signingConfig = signingConfigs.findByName("release")
        }
    }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    kotlinOptions { jvmTarget = "17" }
    testOptions { unitTests.isReturnDefaultValues = true }
}

if (seal != null) {
    val copySeal by tasks.registering(Sync::class) {
        doFirst { check(File(seal, "index.html").exists() && File(seal, "NOTICES.txt").exists()) { "NETSURFER_SEAL has no finished files" } }
        from(seal); into(layout.buildDirectory.dir("seal/seal"))
    }
    android.sourceSets["main"].assets.srcDir(layout.buildDirectory.dir("seal"))
    tasks.named("preBuild") { dependsOn(copySeal) }
}

dependencies {
    implementation("androidx.webkit:webkit:1.18.0")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303") // Android's own is empty in tests
}

import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// The signing key is never in the repository. key.properties has storeFile, storePassword, keyAlias and keyPassword.
val key = Properties().apply { rootProject.file("key.properties").takeIf { it.exists() }?.inputStream()?.use { load(it) } }

android {
    namespace = "com.netsurferbrowser.app"
    compileSdk = 36
    defaultConfig {
        applicationId = "com.netsurferbrowser.app"
        minSdk = 26
        targetSdk = 36
        versionCode = 2
        versionName = "4.3-mobile-preview2"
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

dependencies {
    implementation("androidx.webkit:webkit:1.14.0")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20240303") // Android's own is empty in tests
}

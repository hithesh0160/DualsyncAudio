plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

// Reads AdMob IDs from environment variables (set via GitHub Secrets in CI).
// Falls back to Google's official test IDs when unset or blank so test builds always work.
val admobAppId: String = System.getenv("ADMOB_APP_ID")
    ?.takeIf { it.isNotBlank() }
    ?: "ca-app-pub-3940256099942544~3347511713"
val admobBannerId: String = System.getenv("ADMOB_BANNER_ID")
    ?.takeIf { it.isNotBlank() }
    ?: "ca-app-pub-3940256099942544/6300978111"

android {
    namespace = "com.dualsync.audio"
    compileSdk = 35

    defaultConfig {
        applicationId = "com.dualsync.audio"
        minSdk = 29
        targetSdk = 35
        versionCode = 1
        versionName = "1.0.0"

        manifestPlaceholders["ADMOB_APP_ID"] = admobAppId
        buildConfigField("String", "ADMOB_BANNER_ID", "\"$admobBannerId\"")
    }

    buildFeatures {
        buildConfig = true
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions {
        jvmTarget = "17"
    }
}

dependencies {
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.appcompat:appcompat:1.7.0")
    implementation("com.google.android.material:material:1.12.0")
    implementation("androidx.activity:activity-ktx:1.9.3")
    implementation("com.google.android.gms:play-services-ads:23.6.0")
}

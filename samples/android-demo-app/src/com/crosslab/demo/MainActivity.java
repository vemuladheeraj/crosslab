package com.crosslab.demo;

import android.app.Activity;
import android.os.Bundle;
import android.util.Log;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;

public final class MainActivity extends Activity {
    private static final String TAG = "CrossLabDemo";
    private int count = 0;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        Log.i(TAG, "MainActivity started");

        LinearLayout layout = new LinearLayout(this);
        layout.setOrientation(LinearLayout.VERTICAL);
        layout.setGravity(Gravity.CENTER);
        layout.setPadding(48, 48, 48, 48);

        final TextView status = new TextView(this);
        status.setText("Hello CrossLab");
        status.setTextSize(28f);
        status.setContentDescription("crosslab_status");
        status.setGravity(Gravity.CENTER);
        status.setPadding(0, 0, 0, 32);

        Button button = new Button(this);
        button.setText("Tap me");
        button.setContentDescription("crosslab_tap_button");
        button.setFocusable(true);
        button.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                count++;
                String text = "Tapped " + count + " times";
                status.setText(text);
                Log.i(TAG, text);
            }
        });

        layout.addView(status);
        layout.addView(button);
        setContentView(layout);
    }
}
